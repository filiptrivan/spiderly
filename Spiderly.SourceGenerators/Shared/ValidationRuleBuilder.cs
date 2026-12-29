using Spiderly.SourceGenerators.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Spiderly.SourceGenerators.Shared
{
    public static class ValidationRuleBuilder
    {
        public static List<SpiderValidationRule> GetValidationRules(List<SpiderlyProperty> DTOProperties, SpiderlyClass entity)
        {
            List<SpiderValidationRule> rulesOnDTOProperties = new();
            List<SpiderValidationRule> rulesOnEntityProperties = new();

            foreach (SpiderlyProperty DTOproperty in DTOProperties)
            {
                SpiderValidationRule? rule = GetRuleForProperty(DTOproperty, DTOProperties, entity);

                if (rule != null)
                    rulesOnDTOProperties.Add(rule);
            }

            if (entity != null)
            {
                foreach (SpiderlyProperty property in entity.Properties)
                {
                    SpiderValidationRule? rule = GetRuleForProperty(property, DTOProperties, entity);

                    if (rule != null)
                        rulesOnEntityProperties.Add(rule);
                }
            }

            List<SpiderValidationRule> mergedValidationRules = GetMergedValidationRules(rulesOnDTOProperties, rulesOnEntityProperties, DTOProperties);

            return mergedValidationRules;
        }

        private static SpiderValidationRule? GetRuleForProperty(SpiderlyProperty property, List<SpiderlyProperty> DTOProperties, SpiderlyClass entity)
        {
            // A server-owned property (IsServerOwned): the client never sends it, so any inbound rule (e.g. the
            // rule a [Required] would emit) is structurally unsatisfiable and 422s every save.
            // Skip it entirely — the read DTO keeps the property, but it carries no validation.
            if (property.IsServerOwned(entity))
                return null;

            if (property.Type.IsEnumerable() && !property.Attributes.Any(x => x.Name == "Required"))
                return null;

            string rulePropertyName = GetRulePropertyName(property, entity);
            SpiderlyProperty dtoProperty = DTOProperties.SingleOrDefault(x => x.Name == rulePropertyName);

            if (dtoProperty == null)
                return null;

            List<SpiderValidationRulePart> ruleParts = GetRulePartsForProperty(property, rulePropertyName); // NotEmpty(), Length(0, 70);

            if (ruleParts.Count == 0)
                return null;

            return new SpiderValidationRule
            {
                Property = dtoProperty,
                ValidationRuleParts = ruleParts
            };
        }

        private static string GetRulePropertyName(SpiderlyProperty property, SpiderlyClass entity)
        {
            if (ValidatesForeignKey(property))
                return property.ResolveDTOForeignKeyName(entity);

            if (property.HasUIOrderedOneToManyAttribute())
                return $"Ordered{property.Name}SaveBodyDTO";

            return property.Name;
        }

        /// <summary>
        /// M2O ([WithMany]) and the 1-1 dependent ([WithOne]) both validate against the flattened
        /// {Nav}Id the DTO carries — a required reference nav means "the FK must be set". The
        /// dependent has [WithOne] (not [WithMany]) and IsManyToOneType() is false for it by design,
        /// so it's matched here via IsOneToOneType().
        /// </summary>
        private static bool ValidatesForeignKey(SpiderlyProperty property)
        {
            return (property.HasWithManyAttribute() && property.IsManyToOneType()) || property.IsOneToOneType();
        }

        /// <summary>
        /// <c>[Required]</c> means what ASP.NET Core's <c>RequiredAttribute</c> means: it refuses null, and
        /// on a string an empty or whitespace string. <c>NotEmpty()</c> on any other type also refuses
        /// <c>false</c>, <c>0</c>, a default date and <c>[]</c>, which are legal answers, so those get
        /// <c>NotNull()</c>. A navigation's {Nav}Id keeps <c>NotEmpty()</c>: no row has the id 0.
        /// <c>AllowEmptyStrings</c> is not read, so a <c>[Required]</c> string always refuses "".
        /// </summary>
        private static SpiderValidationRulePart GetRequiredRulePart(SpiderlyProperty property)
        {
            if (ValidatesForeignKey(property) || property.Type.Name == "string")
                return new NotEmptyRulePart();

            return new NotNullRulePart();
        }

        internal static List<SpiderValidationRulePart> GetRulePartsForProperty(SpiderlyProperty property, string rulePropertyName)
        {
            List<SpiderValidationRulePart> ruleParts = new();

            // `[M2MWithMany]` on a junction entity implies required — junction rows can't exist
            // with a null side — but Spiderly's M2M template never writes `[Required]`. Emit the
            // NotEmpty rule here so the switch below doesn't need to special-case it.
            if (property.IsEffectivelyRequired() && property.HasRequiredAttribute() == false)
                ruleParts.Add(new NotEmptyRulePart());

            foreach (SpiderlyAttribute attribute in property.Attributes)
            {
                switch (attribute.Name)
                {
                    case "Required":
                        ruleParts.Add(GetRequiredRulePart(property));
                        break;
                    case "StringLength":
                        // [StringLength] ctor requires a non-optional maximumLength arg, so Value is
                        // always populated when the attribute is present.
                        string? minValue = FindMinValueForStringLength(attribute.Value!);
                        string maxValue = FindMaxValueForStringLength(attribute.Value!);
                        if (minValue == null)
                        {
                            ruleParts.Add(new MaximumLengthRulePart(int.Parse(maxValue)));
                        }
                        else if (minValue == maxValue)
                        {
                            ruleParts.Add(new ExactLengthRulePart(int.Parse(minValue)));
                        }
                        else
                        {
                            ruleParts.Add(new LengthRangePart(int.Parse(minValue), int.Parse(maxValue)));
                        }
                        break;
                    case "Precision":
                        // [Precision] (Microsoft.EntityFrameworkCore.PrecisionAttribute) ctor requires a
                        // precision arg, so Value is always populated.
                        string[] precisionParts = attribute.Value!.Split(',');
                        ruleParts.Add(new PrecisionScaleRulePart(
                            int.Parse(precisionParts[0].Trim()),
                            int.Parse(precisionParts[1].Trim())
                        ));
                        break;
                    case "Range":
                        // [Range] (System.ComponentModel.DataAnnotations.RangeAttribute) ctor requires
                        // min/max args, so Value is always populated.
                        string[] rangeParts = attribute.Value!.Split(',');
                        ruleParts.Add(new GreaterThanOrEqualToRulePart(rangeParts[0].Trim()));
                        ruleParts.Add(new LessThanOrEqualToRulePart(rangeParts[1].Trim()));
                        break;
                    case "GreaterThanOrEqualTo":
                        // [GreaterThanOrEqualTo] ctor requires a non-optional 'number' arg, so Value is
                        // always populated.
                        ruleParts.Add(new GreaterThanOrEqualToRulePart(attribute.Value!));
                        break;
                    case "Email":
                        ruleParts.Add(new EmailAddressRulePart());
                        break;
                    default:
                        break;
                }
            }

            // If there is no Required attribute, we should let user save null to database
            if (ruleParts.Count > 0 && property.IsEffectivelyRequired() == false)
            {
                if (property.Type.Name == "string")
                {
                    ruleParts.Add(new UnlessRulePart($"i => string.IsNullOrEmpty(i.{rulePropertyName})"));
                }
                else
                {
                    ruleParts.Add(new UnlessRulePart($"i => i.{rulePropertyName} == null"));
                }
            }

            return ruleParts;
        }

        /// <summary>
        /// Getting merged validation rules for the single object (DTO + Entity).
        /// DTO property rules take priority — duplicate rule parts from entity properties are removed.
        /// </summary>
        private static List<SpiderValidationRule> GetMergedValidationRules(
            List<SpiderValidationRule> rulesOnDTOProperties,
            List<SpiderValidationRule> rulesOnEntityProperties,
            List<SpiderlyProperty> DTOProperties
        )
        {
            List<SpiderValidationRule> mergedRules = new();

            foreach (IGrouping<string, SpiderValidationRule> ruleGroup in rulesOnDTOProperties.Concat(rulesOnEntityProperties).GroupBy(x => x.Property.Name))
            {
                List<SpiderValidationRulePart> rulePartsOnDTOProperties = rulesOnDTOProperties.Where(x => x.Property.Name == ruleGroup.Key).SelectMany(x => x.ValidationRuleParts).ToList();
                List<SpiderValidationRulePart> rulePartsOnEntityProperties = rulesOnEntityProperties.Where(x => x.Property.Name == ruleGroup.Key).SelectMany(x => x.ValidationRuleParts).ToList();

                RemoveDuplicateRuleParts([rulePartsOnEntityProperties], rulePartsOnDTOProperties);

                List<SpiderValidationRulePart> mergedRuleParts = rulePartsOnDTOProperties.Concat(rulePartsOnEntityProperties).ToList();

                mergedRules.Add(new SpiderValidationRule
                {
                    Property = DTOProperties.Where(x => x.Name == ruleGroup.Key).Single(),
                    ValidationRuleParts = mergedRuleParts
                });
            }

            return mergedRules;
        }

        private static void RemoveDuplicateRuleParts(List<List<SpiderValidationRulePart>> rulePartsToRemove, List<SpiderValidationRulePart> priorRuleParts)
        {
            List<Type> priorRulePartTypes = priorRuleParts.Select(x => x.GetType()).ToList();

            foreach (List<SpiderValidationRulePart> ruleParts in rulePartsToRemove)
                ruleParts.RemoveAll(part => priorRulePartTypes.Any(type => part.GetType() == type));
        }

        /// <summary>
        /// </summary>
        /// <param name="input">"70, MinimumLength = 5"</param>
        /// <returns></returns>
        internal static string? FindMinValueForStringLength(string input)
        {
            string pattern = @"MinimumLength\s*=\s*(\d+)";

            Match match = Regex.Match(input, pattern);

            if (match.Success)
                return match.Groups[1].Value;
            else
                return null;
        }

        /// <summary>
        /// </summary>
        /// <param name="input">"70, MinimumLength = 5"</param>
        /// <returns></returns>
        internal static string FindMaxValueForStringLength(string input)
        {
            return input.Split(',').First().Replace(" ", "");
        }
    }
}
