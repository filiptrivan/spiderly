using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Spiderly.SourceGenerators.Angular
{
    /// <summary>
    /// Writes the <c>import</c> lines of <c>base-details.generated.ts</c>. Each module may give a set of names; the
    /// file imports only the names its components spell, sorted, one on each line. So a new DTO adds no line until
    /// a component uses it, and two changes that each add a used name add two different lines, not one shared line
    /// (umbrella ADR 0385, decision 8).
    /// </summary>
    internal static class NgDetailsImportGenerator
    {
        private static readonly Regex TypeScriptIdentifier = new(@"[A-Za-z_$][A-Za-z0-9_$]*", RegexOptions.Compiled);

        /// <param name="components">The generated component code that follows the imports. A name is used when it
        /// stands in it as a whole identifier.</param>
        internal static string GetImports(string components, List<SpiderlyClass> customDTOClasses, List<SpiderlyClass> entities, List<SpiderlyClass> currentProjectEntities)
        {
            HashSet<string> used = new(TypeScriptIdentifier.Matches(components).Cast<Match>().Select(x => x.Value), StringComparer.Ordinal);

            return string.Join("\n", GetImportableNames(customDTOClasses, entities, currentProjectEntities)
                .Select(module => (module.From, Names: module.Names.Where(used.Contains).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList()))
                .Where(module => module.Names.Count > 0)
                .Select(module => $$"""
import {
{{string.Join("\n", module.Names.Select(name => $"    {name},"))}}
} from '{{module.From}}';
"""));
        }

        /// <summary>
        /// Every name the components may use, by the module that exports it, in a fixed module order.
        /// </summary>
        private static List<(string From, IEnumerable<string> Names)> GetImportableNames(List<SpiderlyClass> customDTOClasses, List<SpiderlyClass> entities, List<SpiderlyClass> currentProjectEntities)
        {
            return new()
            {
                ("@angular/core", new[] { "Component", "EventEmitter", "Input", "Output", "TemplateRef" }),
                ("@angular/common", new[] { "CommonModule" }),
                ("@angular/forms", new[] { "FormsModule", "ReactiveFormsModule" }),
                ("@angular/router", new[] { "ActivatedRoute" }),
                ("@jsverse/transloco", new[] { "TranslocoDirective", "TranslocoService" }),
                ("primeng/api", new[] { "MenuItem" }),
                ("primeng/autocomplete", new[] { "AutoCompleteCompleteEvent" }),
                ("primeng/checkbox", new[] { "CheckboxChangeEvent" }),
                ("primeng/dropdown", new[] { "DropdownChangeEvent" }),
                ("rxjs", new[] { "combineLatest", "firstValueFrom", "forkJoin", "map", "Observable", "of", "Subscription" }),
                ("spiderly", new[]
                {
                    "AllClickEvent", "BaseEntity", "BaseFormService", "CardSkeletonComponent", "Column", "EditorImageUploadResult",
                    "Filter", "getPrimengAutocompleteNamebookOptions", "getPrimengDropdownNamebookOptions", "IndexCardComponent",
                    "IsAuthorizedForSaveEvent", "LastMenuIconIndexClicked", "LazyLoadSelectedIdsResult", "Namebook", "nameof",
                    "PrimengOption", "SpiderlyButton", "SpiderlyControlsModule", "SpiderlyDataTableComponent", "SpiderlyFileSelectEvent",
                    "SpiderlyFormArray", "SpiderlyFormControl", "SpiderlyFormGroup", "SpiderlyPanelsModule",
                }),
                ("src/app/business/services/validators/validators", new[] { "ValidatorService" }),
                ("../services/api/api.service", new[] { "ApiService" }),
                ("../services/auth/auth.service", new[] { "AuthService" }),
                ("../entities/entities.generated", customDTOClasses.Select(x => Helpers.RemoveDtoSuffix(x.Name))
                    .Concat(entities.SelectMany(x => new[] { x.Name, $"{x.Name}SaveBody", $"{x.Name}MainUIForm" }))),
                ("../enums/enums.generated", GetEnumNamebookListNames(currentProjectEntities, entities, customDTOClasses)),
            };
        }

        /// <summary>
        /// The generated <c>get{Enum}NamebookList</c> builder of every enum that renders as a dropdown on a generated
        /// entity component, from the same per-entity dropdown walk as the option-population emitter
        /// (<see cref="NgDetailsPropertyBlockGenerator.GetEnumDropdownContexts"/>) and the same
        /// <see cref="DetailsUIExtensions.GeneratesDetailsComponent"/> entity filter as the component emitter.
        /// </summary>
        private static IEnumerable<string> GetEnumNamebookListNames(List<SpiderlyClass> currentProjectEntities, List<SpiderlyClass> entities, List<SpiderlyClass> customDTOClasses)
        {
            return currentProjectEntities
                .Where(x => x.GeneratesDetailsComponent())
                .SelectMany(entity => NgDetailsPropertyBlockGenerator.GetEnumDropdownContexts(entity, entities, customDTOClasses))
                .Select(context => $"get{context.Property.Type.CoreName}NamebookList");
        }
    }
}
