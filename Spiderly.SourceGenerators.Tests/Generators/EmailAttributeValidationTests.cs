using FluentValidation;
using FluentValidation.Results;
using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Angular;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Net;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// Pins the server rule an <c>[Email]</c> property gets (<see cref="FluentValidationGenerator"/>): it
/// refuses two dots in a row, since from .NET 10 <c>System.Net.Mail.MailAddress</c> throws on such an
/// address and the mail never goes. The snapshot shows the emitted rule; the runtime test runs the
/// generated validator, so the rule is proven to refuse, not only to be written.
/// </summary>
public class EmailAttributeValidationTests
{
    private const string EntityName = "EmailProbeContact";

    private static readonly string Source = $$"""
        using System.ComponentModel.DataAnnotations;
        using Spiderly.Shared.Attributes.Entity;
        using Spiderly.Shared.BaseEntities;

        namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
        {
            [SpiderlyEntity]
            public class {{EntityName}} : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                [Email]
                [StringLength(70, MinimumLength = 5)]
                public string Email { get; set; } = null!;
            }
        }
        """;

    private static readonly Lazy<Assembly> Emitted = new(EmitAndLoad);

    [Fact]
    public Task EmailProperty_EmitsNoConsecutiveDotsAfterEmailAddress()
    {
        GeneratorDriver driver = GeneratorTestHarness.Run<FluentValidationGenerator>(Source);
        return Verify(driver);
    }

    [Theory]
    [InlineData("a..b@example.com")]
    [InlineData("a@example..com")]
    public void GeneratedValidator_RefusesTwoDotsInARow(string email)
    {
        ValidationResult result = Validate(email);

        ValidationFailure failure = Assert.Single(result.Errors);
        Assert.Equal("Email", failure.PropertyName);
        Assert.Equal("NoConsecutiveDotsValidator", failure.ErrorCode);
        Assert.Equal("'Email' is not a valid email address.", failure.ErrorMessage);
    }

    [Fact]
    public void GeneratedValidator_AcceptsOneDotInTheLocalPart()
    {
        Assert.True(Validate("a.b@example.com").IsValid);
    }

    // The admin's form refuses the same address before the save, so the person sees the error at once.
    [Fact]
    public void ClientValidator_RefusesTwoDotsInARow()
    {
        string file = NgValidatorsGenerator.GetValidatorsFileContent(
        [
            new SpiderlyClass
            {
                Name = EntityName,
                Attributes = [new SpiderlyAttribute { Name = "SpiderlyEntity" }],
                Properties = [new SpiderlyProperty { Name = "Email", Type = "string", Attributes = [new SpiderlyAttribute { Name = "Email" }] }],
            },
            new SpiderlyClass
            {
                Name = $"{EntityName}DTO",
                Attributes = [new SpiderlyAttribute { Name = "SpiderlyDTO" }],
                Properties = [new SpiderlyProperty { Name = "Email", Type = "string" }],
            },
        ]);

        Assert.Contains(@"const emailAddressRule = /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value) && !value.includes('..');", file);
    }

    private static ValidationResult Validate(string email)
    {
        string ns = $"{GeneratedCodeCompilationHarness.AppName}.Business";
        Type dtoType = Emitted.Value.GetType($"{ns}.DTO.{EntityName}DTO")
            ?? throw new InvalidOperationException($"{EntityName}DTO not found in the emitted assembly.");
        Type rulesType = Emitted.Value.GetType($"{ns}.ValidationRules.{EntityName}DTOValidationRules")
            ?? throw new InvalidOperationException($"{EntityName}DTOValidationRules not found in the emitted assembly.");

        object dto = Activator.CreateInstance(dtoType)!;
        dtoType.GetProperty("Email")!.SetValue(dto, email);
        IValidator validator = (IValidator)Activator.CreateInstance(rulesType)!;

        // The English default message, whatever the machine's culture.
        System.Globalization.CultureInfo previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            Type contextType = typeof(ValidationContext<>).MakeGenericType(dtoType);
            return validator.Validate((IValidationContext)Activator.CreateInstance(contextType, dto)!);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    private static Assembly EmitAndLoad()
    {
        Compilation compilation = GeneratedCodeCompilationHarness.CompileAllGenerators(
            out ImmutableArray<Diagnostic> generatorDiagnostics,
            extraSources: [Source]);

        string[] generatorErrors = generatorDiagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(GeneratedCodeCompilationHarness.Describe)
            .ToArray();
        Assert.Empty(generatorErrors);

        using MemoryStream peStream = new();
        var emitResult = compilation.Emit(peStream);
        string[] emitErrors = emitResult.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(GeneratedCodeCompilationHarness.Describe)
            .Distinct()
            .ToArray();
        Assert.True(emitResult.Success, string.Join("\n", emitErrors));

        return Assembly.Load(peStream.ToArray());
    }
}
