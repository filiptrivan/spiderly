using FluentValidation;
using FluentValidation.Results;
using Microsoft.CodeAnalysis;
using Spiderly.Shared.FluentValidation;
using Spiderly.SourceGenerators.Angular;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Net;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System;
using System.Globalization;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// Pins the rule an <c>[Email]</c> property gets against two dots in a row (why:
/// <see cref="NoConsecutiveDotsValidator{T}"/>). The snapshot shows the emitted server rule; the runtime
/// tests run the generated validator, so the rule is proven to refuse, not only to be written.
/// </summary>
public class EmailAttributeValidationTests(EmailAttributeValidationTests.EmittedProbe probe) : IClassFixture<EmailAttributeValidationTests.EmittedProbe>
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

    /// <summary>
    /// The generated DTO and its validation rules, compiled once for the class. Measured 2026-12-23 on the Factory
    /// box, run alone: the compile took 4 s of the first runtime test's time, and its rows took 2 ms or less.
    /// xUnit charged the compile to whichever test ran first, so the fixture pays it before the first test, as
    /// <see cref="GeneratedSaveProbeCollection"/> does. Each test's time is then its own validation.
    /// </summary>
    public sealed class EmittedProbe
    {
        internal Assembly Assembly { get; } =
            GeneratedCodeCompilationHarness.EmitAndLoadWith([new EntitiesToDTOGenerator(), new FluentValidationGenerator()], Source);
    }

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
        Assert.Equal(nameof(NoConsecutiveDotsValidator<object>), failure.ErrorCode);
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

    private ValidationResult Validate(string email)
    {
        string ns = $"{GeneratedCodeCompilationHarness.AppName}.Business";
        Type dtoType = probe.Assembly.GetType($"{ns}.DTO.{EntityName}DTO")
            ?? throw new InvalidOperationException($"{EntityName}DTO not found in the emitted assembly.");
        Type rulesType = probe.Assembly.GetType($"{ns}.ValidationRules.{EntityName}DTOValidationRules")
            ?? throw new InvalidOperationException($"{EntityName}DTOValidationRules not found in the emitted assembly.");

        object dto = Activator.CreateInstance(dtoType)!;
        dtoType.GetProperty("Email")!.SetValue(dto, email);
        IValidator validator = (IValidator)Activator.CreateInstance(rulesType)!;

        // The English default message, whatever the machine's culture.
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        try
        {
            Type contextType = typeof(ValidationContext<>).MakeGenericType(dtoType);
            return validator.Validate((IValidationContext)Activator.CreateInstance(contextType, dto)!);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
