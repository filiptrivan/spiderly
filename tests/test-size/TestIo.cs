using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Spiderly.Tests.Size
{
    /// <summary>
    /// The tests of a compiled test assembly, each with its <c>Size</c> trait and the I/O that its code reaches: a database
    /// context, an HTTP client or a process. <see cref="TestSizeTests"/> judges them.
    /// <para>A test's code is the test, its class's constructor and disposal, its fixtures and each helper they call. A type
    /// that the code creates counts with each of its virtual methods, since a caller outside the test code may call them. The
    /// rule reads the type, not what answers: an <c>HttpClient</c> over a stub handler and a context over an in-memory
    /// database count too.</para>
    /// <para>It follows a call into the shipped code (<c>Spiderly.*.dll</c> beside the tests), and there only a new I/O object
    /// or a process start counts: a service that takes its context or client got it from the test code. It does not see what
    /// the dependency injection container builds, code that a test compiles as it runs, a call through an interface of the
    /// shipped code, a file or a socket.</para>
    /// </summary>
    internal static class TestIo
    {
        /// <summary>The types that do I/O, a type derived from one included. By name, since not each test project references EF Core.</summary>
        private static readonly string[] IoTypes =
            ["Microsoft.EntityFrameworkCore.DbContext", "System.Net.Http.HttpClient", "System.Diagnostics.Process"];

        /// <summary>One test, as its class runs it: a base class's test comes once for each class that inherits it.</summary>
        /// <param name="Class">The full name of the class that runs the test.</param>
        /// <param name="Runs">Whether xUnit runs the class: it runs a public one only.</param>
        /// <param name="Method">The test method's name.</param>
        /// <param name="Marks">Each <c>Size</c> trait that the test carries.</param>
        /// <param name="Io">The type it reaches and the method that holds the use, or null.</param>
        internal sealed record Test(string Class, bool Runs, string Method, IReadOnlyList<Mark> Marks, string? Io);

        /// <summary>A <c>Size</c> trait: what declares it (an assembly, a class or a method) and its value.</summary>
        internal sealed record Mark(string Owner, string Size);

        /// <summary>Every test of the compiled <paramref name="assembly"/>, a build output that holds its dependencies.</summary>
        internal static IReadOnlyList<Test> Read(string assembly)
        {
            string output = Path.GetDirectoryName(assembly) ?? "";
            List<ModuleDefinition> modules = [];
            using DefaultAssemblyResolver resolver = new();
            resolver.AddSearchDirectory(output);
            try
            {
                List<TypeDefinition> TypesOf(string path)
                {
                    ModuleDefinition module = ModuleDefinition.ReadModule(path, new ReaderParameters { AssemblyResolver = resolver });
                    modules.Add(module);
                    return module.GetTypes().ToList();
                }

                List<TypeDefinition> shipped = Directory.EnumerateFiles(output, "Spiderly.*.dll")
                    .Where(path => path != assembly)
                    .Order(StringComparer.Ordinal)
                    .SelectMany(TypesOf)
                    .ToList();
                TestCode code = new(TypesOf(assembly), shipped);
                return code.TestClasses.SelectMany(code.TestsOf).ToList();
            }
            finally
            {
                foreach (ModuleDefinition module in modules)
                    module.Dispose();
            }
        }

        /// <summary>The methods of the test code and of the shipped code, and which of them reach I/O.</summary>
        private sealed class TestCode
        {
            private readonly HashSet<TypeDefinition> _tests;
            private readonly Dictionary<string, TypeDefinition> _types;
            private readonly ILookup<string, TypeDefinition> _collections;
            private readonly Dictionary<TypeReference, bool> _isIo = [];
            private readonly Dictionary<MethodDefinition, string> _io;

            public TestCode(IReadOnlyList<TypeDefinition> tests, IReadOnlyList<TypeDefinition> shipped)
            {
                _tests = [.. tests];
                // The compiler writes some types into each assembly (<Module>), so a name can come twice.
                _types = tests.Concat(shipped).GroupBy(type => type.FullName).ToDictionary(group => group.Key, group => group.First());
                _collections = tests
                    .SelectMany(type => XunitAttributes(type, "CollectionDefinitionAttribute").Select(attribute => (Name: FirstText(attribute), Type: type)))
                    .ToLookup(definition => definition.Name, definition => definition.Type);
                _io = ReachIo();
            }

            public IEnumerable<TypeDefinition> TestClasses =>
                _tests.Where(type => type is { IsClass: true, IsAbstract: false } && Hierarchy(type).Any(level => level.Methods.Any(IsTest)));

            public IEnumerable<Test> TestsOf(TypeDefinition type)
            {
                List<TypeDefinition> hierarchy = Hierarchy(type).ToList();
                List<Mark> marks = Marks(type.Module.Assembly, type.Module.Assembly.Name.Name)
                    .Concat(hierarchy.SelectMany(level => Marks(level, NameOf(level))))
                    .ToList();
                string? classIo = Started(type).Concat(hierarchy.SelectMany(Fixtures).SelectMany(Started)).Select(IoOf).FirstOrDefault(io => io != null);
                return hierarchy.SelectMany(level => level.Methods).Where(IsTest).Select(method => new Test(
                    NameOf(type),
                    IsVisible(type),
                    method.Name,
                    [.. marks, .. Marks(method, $"{NameOf(method.DeclaringType)}.{method.Name}")],
                    IoOf(method) ?? classIo));
            }

            private string? IoOf(MethodDefinition method) => _io.GetValueOrDefault(method);

            /// <summary>Each method that reaches I/O, with the type it reaches and the method that holds the use.</summary>
            private Dictionary<MethodDefinition, string> ReachIo()
            {
                Dictionary<MethodDefinition, string> reached = [];
                Dictionary<MethodDefinition, List<MethodDefinition>> callers = [];
                Queue<MethodDefinition> next = new();
                foreach (MethodDefinition method in _types.Values.SelectMany(type => type.Methods))
                {
                    if (HeldIo(method) is { } io)
                    {
                        reached[method] = $"{io} in {WrittenName(method)}";
                        next.Enqueue(method);
                    }

                    foreach (MethodDefinition callee in CalleesOf(method).Distinct())
                    {
                        if (!callers.TryGetValue(callee, out List<MethodDefinition>? known))
                            callers[callee] = known = [];
                        known.Add(method);
                    }
                }

                while (next.TryDequeue(out MethodDefinition? callee))
                    foreach (MethodDefinition caller in callers.GetValueOrDefault(callee) ?? [])
                        if (reached.TryAdd(caller, reached[callee]))
                            next.Enqueue(caller);
                return reached;
            }

            /// <summary>The method as its source names it: an async body is <c>MoveNext</c> of a type named <c>&lt;Method&gt;d__4</c>.</summary>
            private static string WrittenName(MethodDefinition method) =>
                method is { Name: "MoveNext", DeclaringType: { DeclaringType: { } writer, Name: ['<', ..] machine } }
                    ? $"{NameOf(writer)}.{machine[1..machine.IndexOf('>')]}"
                    : $"{NameOf(method.DeclaringType)}.{method.Name}";

            /// <summary>
            /// The name of the I/O type that the body of <paramref name="method"/> holds. Test code holds one when it uses its
            /// member, or takes it as a type argument or a result (<c>Task&lt;HttpClient&gt;</c> too). Shipped code holds one
            /// when it makes it.
            /// </summary>
            private string? HeldIo(MethodDefinition method) =>
                (_tests.Contains(method.DeclaringType)
                    ? Operands(method)
                        .SelectMany(member => new[] { member.DeclaringType, (member as MethodReference)?.ReturnType }
                            .Concat(((member as MethodReference)?.ReturnType as GenericInstanceType)?.GenericArguments ?? [])
                            .Concat(member is GenericInstanceMethod generic ? generic.GenericArguments : []))
                    : Operands(method).Where(member => member.Name is ".ctor" or "Start").Select(member => member.DeclaringType))
                .OfType<TypeReference>()
                .FirstOrDefault(IsIo)?.Name;

            private bool IsIo(TypeReference type)
            {
                if (type.IsGenericParameter || type.IsArray)
                    return false;
                TypeReference element = type.GetElementType();
                if (_isIo.TryGetValue(element, out bool known))
                    return known;
                // A framework assembly that the output does not hold gives no definition: its name is all there is to read.
                bool io = IoTypes.Contains(element.FullName);
                try
                {
                    io = io || element.Resolve()?.BaseType is { } parent && IsIo(parent);
                }
                catch (AssemblyResolutionException)
                {
                }

                return _isIo[element] = io;
            }

            private static IEnumerable<MemberReference> Operands(MethodDefinition method) =>
                method.HasBody ? method.Body.Instructions.Select(instruction => instruction.Operand).Where(operand => operand is MethodReference or FieldReference).Cast<MemberReference>() : [];

            private IEnumerable<MethodDefinition> CalleesOf(MethodDefinition method)
            {
                foreach (MemberReference member in Operands(method))
                {
                    if (Declared(member.DeclaringType) is not { } type)
                        continue;
                    if (type.GetStaticConstructor() is { } start)
                        yield return start;
                    if (member is not MethodReference call)
                        continue;
                    MethodReference called = call.GetElementMethod();
                    foreach (MethodDefinition callee in type.Methods.Where(own => own.Name == called.Name && own.Parameters.Count == called.Parameters.Count))
                        yield return callee;
                    if (called.Name == ".ctor" && _tests.Contains(type))
                        foreach (MethodDefinition own in Virtuals(type))
                            yield return own;
                }

                // An async method's or an iterator's body is in a type of its own.
                foreach (CustomAttribute machine in method.CustomAttributes.Where(attribute => attribute.AttributeType.Name.EndsWith("StateMachineAttribute", StringComparison.Ordinal)))
                    if (machine.ConstructorArguments[0].Value is TypeReference body && Declared(body) is { } machineType)
                        foreach (MethodDefinition move in machineType.Methods.Where(own => own.Name == "MoveNext"))
                            yield return move;
            }

            /// <summary>What xUnit runs of <paramref name="type"/> with no call: its constructors, and its start and disposal.</summary>
            private IEnumerable<MethodDefinition> Started(TypeDefinition type) => type.GetConstructors().Concat(Virtuals(type));

            /// <summary>The fixtures of <paramref name="type"/>, a class's own and its collection's.</summary>
            private IEnumerable<TypeDefinition> Fixtures(TypeDefinition type) =>
                XunitAttributes(type, "CollectionAttribute")
                    .SelectMany(attribute => _collections[FirstText(attribute)])
                    .Prepend(type)
                    .SelectMany(holder => holder.Interfaces)
                    .Select(implemented => implemented.InterfaceType)
                    .OfType<GenericInstanceType>()
                    .Where(implemented => implemented.Name is "IClassFixture`1" or "ICollectionFixture`1")
                    .Select(implemented => Declared(implemented.GenericArguments[0]))
                    .OfType<TypeDefinition>();

            /// <summary><paramref name="type"/> and its base classes, as far as the test code or the shipped code declares them.</summary>
            private IEnumerable<TypeDefinition> Hierarchy(TypeDefinition type)
            {
                for (TypeDefinition? level = type; level != null; level = level.BaseType is { } parent ? Declared(parent) : null)
                    yield return level;
            }

            /// <summary>The virtual methods of <paramref name="type"/> and of its base classes in the test code.</summary>
            private IEnumerable<MethodDefinition> Virtuals(TypeDefinition type) =>
                Hierarchy(type).Where(_tests.Contains).SelectMany(level => level.Methods).Where(method => method.IsVirtual);

            /// <summary>The type that <paramref name="type"/> names, when the test code or the shipped code declares it.</summary>
            private TypeDefinition? Declared(TypeReference type) => _types.GetValueOrDefault(type.GetElementType().FullName);

            private static bool IsVisible(TypeDefinition type) => type.IsNested ? type.IsNestedPublic && IsVisible(type.DeclaringType) : type.IsPublic;

            private static bool IsTest(MethodDefinition method) => XunitAttributes(method, "FactAttribute", "TheoryAttribute").Any();

            private static IEnumerable<Mark> Marks(ICustomAttributeProvider owner, string name) =>
                XunitAttributes(owner, "TraitAttribute", "AssemblyTraitAttribute")
                    .Where(attribute => FirstText(attribute) == "Size")
                    .Select(attribute => new Mark(name, attribute.ConstructorArguments[1].Value as string ?? ""));

            private static IEnumerable<CustomAttribute> XunitAttributes(ICustomAttributeProvider owner, params string[] names) =>
                owner.CustomAttributes.Where(attribute => attribute.AttributeType.Namespace == "Xunit" && names.Contains(attribute.AttributeType.Name));

            private static string FirstText(CustomAttribute attribute) => attribute.ConstructorArguments.FirstOrDefault().Value as string ?? "";

            /// <summary>The name of <paramref name="type"/> as reflection gives it, a nested type after a <c>+</c>.</summary>
            private static string NameOf(TypeDefinition type) => type.FullName.Replace('/', '+');
        }
    }
}
