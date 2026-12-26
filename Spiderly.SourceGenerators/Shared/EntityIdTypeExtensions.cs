using Spiderly.SourceGenerators.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Resolves an entity's primary-key type and the names that depend on it.
    /// </summary>
    public static class EntityIdTypeExtensions
    {
        /// <summary>
        /// The entity's primary-key type. This is the one to call: every site that emits an id type into
        /// generated code needs a real type, and a junction — which has none — is a generator bug rather
        /// than something to paper over. Use <see cref="GetIdTypeOrNull"/> only when the caller genuinely
        /// handles "no id".
        /// </summary>
        public static string GetIdType(
            this SpiderlyClass c,
            List<SpiderlyClass> classes,
            [CallerMemberName] string caller = "")
        {
            return c.GetIdTypeOrNull(classes)
                // Reaching here means a generator asked a many-to-many junction for a key type it cannot
                // have — a framework bug, not consumer input, so it surfaces as SPIDERLY024 naming the
                // generator rather than writing the literal text "null" into emitted C#. The caller name
                // is path-free (so it stays snapshot-stable) and points straight at the offending site.
                ?? throw new InvalidOperationException(
                    $"Entity '{c.Name}' has no id type (many-to-many junctions have no primary key), " +
                    $"but '{caller}' requires one.");
        }

        /// <summary>
        /// The entity's primary-key type, or <c>null</c> for a keyless many-to-many junction, which has none.
        /// Prefer <see cref="GetIdType"/> unless the caller genuinely handles the null.
        /// <para>
        /// Reads <see cref="SpiderlyClass.IdType"/> when the factory has already resolved it — the normal
        /// path — and falls back to resolving on the spot for a hand-built <see cref="SpiderlyClass"/> that
        /// never went through <see cref="SpiderlyClassFactory.GetSpiderlyClasses"/> (tests, and the
        /// referenced-assembly instances a generator may inspect before that pass runs).
        /// </para>
        /// </summary>
        public static string? GetIdTypeOrNull(this SpiderlyClass? c, List<SpiderlyClass> classes)
            => c?.IdType ?? c.ResolveIdType(classes);

        /// <summary>
        /// Walks the base chain to the <c>BusinessObject&lt;T&gt;</c> type argument. Call this only to POPULATE
        /// <see cref="SpiderlyClass.IdType"/>; everything else should read that property (directly, or through
        /// <see cref="GetIdType"/> / <see cref="GetIdTypeOrNull"/>) so the walk happens once per compilation.
        /// </summary>
        internal static string? ResolveIdType(this SpiderlyClass? c, List<SpiderlyClass> classes)
        {
            if (c == null)
            {
                throw SpiderlyDiagnostics.Create(
                    SpiderlyDiagnostics.EntityMissingBusinessObjectBase,
                    null,
                    "<unknown>", "<null>");
            }

            // A KEYLESS many-to-many junction has no Id, so there is no id type — and null is the
            // ESTABLISHED contract, not an oversight. Generators iterate every entity, junctions included,
            // and simply don't use the result on the junction branch (ComplexManyToManyList emission depends
            // on this). Throwing here instead breaks that generation outright; pinned by
            // LatentNullContractTests.GetIdType_OnAManyToManyJunction_ReturnsNull.
            //
            // BOTH halves of this condition are load-bearing, and neither alone is correct:
            //   - Without HasM2MAttribute(), "no base class" alone means junction — so a consumer who merely
            //     forgot ': BusinessObject<long>' is reported as one, and the SPIDERLY010 throw at the bottom
            //     of this method (written for exactly that) becomes unreachable. They then read SPIDERLY024's
            //     "This is a bug in Spiderly — please report it" for their own typo.
            //   - Without the BaseType check, a DECLARED junction that carries a key is nulled out. That is a
            //     real shape: the e2e fixture ProjectMember is [M2M] and BusinessObject<long>.
            // Pinned in both directions by GetIdType_OnAnEntityThatForgotItsBase_ReportsTheMissingBase_NotAJunction
            // and GetIdType_OnAKeyedManyToManyJunction_ReturnsItsDeclaredIdType.
            if (c.BaseType == null && c.HasM2MAttribute())
                return null;

            string? baseType = c.BaseType; //BaseClass<long>

            while (baseType != null && baseType.Contains("<") == false)
            {
                SpiderlyClass baseClass = classes.SingleOrDefault(x => x.Name == baseType);

                if (baseClass == null)
                {
                    throw SpiderlyDiagnostics.Create(
                        SpiderlyDiagnostics.EntityMissingBusinessObjectBase,
                        c.Location,
                        c.Name, baseType);
                }

                baseType = baseClass.BaseType; //BaseClass<long>
            }

            if (baseType != null && baseType.Contains("<"))
            {
                string idType = Helpers.ExtractTypeFromGenericType(baseType);

                if (!idType.IsAllowedPrimaryKeyType())
                {
                    // Only needed for the message, so it is not allocated on the success path.
                    string baseClassName = baseType.Substring(0, baseType.IndexOf('<'));

                    throw SpiderlyDiagnostics.Create(
                        SpiderlyDiagnostics.UnsupportedPrimaryKeyType,
                        c.Location,
                        c.Name, baseClassName, idType);
                }

                return idType;
            }

            throw SpiderlyDiagnostics.Create(
                SpiderlyDiagnostics.EntityMissingBusinessObjectBase,
                c.Location,
                c.Name, baseType ?? "<none>");
        }

        /// <summary>
        /// Returns <c>true</c> when <paramref name="idType"/> is one of the C# types
        /// permitted as a Spiderly entity primary key (<c>int</c>, <c>long</c>, <c>byte</c>).
        /// Backs the SPIDERLY018 diagnostic emitted by <see cref="GetIdType"/>.
        /// </summary>
        public static bool IsAllowedPrimaryKeyType(this string idType)
        {
            return idType == "int" || idType == "long" || idType == "byte";
        }

        public static string? GetTableFilterAdditionalFilterPropertyName(this string idType)
        {
            if (idType == "int" || idType == "int?")
            {
                return "AdditionalFilterIdInt";
            }
            else if (idType == "long" || idType == "long?")
            {
                return "AdditionalFilterIdLong";
            }
            else if (idType == "byte" || idType == "byte?")
            {
                return "AdditionalFilterIdByte";
            }

            return null;
        }
    }
}
