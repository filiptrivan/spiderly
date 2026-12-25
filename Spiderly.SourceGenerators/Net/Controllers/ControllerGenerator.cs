using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Generates base API controller classes (`{YourAppName}BaseControllers.generated.cs`)
    /// within the `{YourBaseNamespace}.Controllers` namespace. These base controllers provide
    /// generic CRUD endpoints for your entities, leveraging corresponding business services.
    /// </summary>
    [Generator]
    public class ControllerGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            //#if DEBUG
            //            if (!Debugger.IsAttached)
            //            {
            //                Debugger.Launch();
            //            }
            //#endif
            var combined = PipelineFactory.CreatePipelineWithCallingPath(context,
                new List<ClassCategoryCodes> { ClassCategoryCodes.Controllers },
                new List<ClassCategoryCodes> { ClassCategoryCodes.Entities, ClassCategoryCodes.DTO, ClassCategoryCodes.Services });

            var combinedWithEnums = combined
                .Combine(PipelineFactory.GetSpiderlyEnumNamesProvider(context.SyntaxProvider))
                .Combine(PipelineFactory.GetNullableContextProvider(context));

            context.RegisterSafeImplementationSourceOutput(combinedWithEnums, static (spc, source) =>
            {
                var ((combinedSource, enumNames), nullableContext) = source;
                var (classesAndEntitiesAndPath, config) = combinedSource;
                var (classesAndEntities, callingPath) = classesAndEntitiesAndPath;
                var (classes, referencedClasses) = classesAndEntities;

                Execute(classes, referencedClasses, enumNames, callingPath, config, nullableContext, spc);
            });
        }

        private static void Execute(IList<ClassDeclarationSyntax> classes, List<SpiderlyClass> referencedProjectEntitiesAndServices, ImmutableArray<string> spiderlyEnumNames, string callingProjectDirectory, SpiderlyConfig config, NullableContextOptions nullableContext, SourceProductionContext context)
        {
            if (classes.Count == 0)
                return;

            if (!config.IsGeneratorEnabled(nameof(ControllerGenerator)))
                return;

            if (callingProjectDirectory.Contains(".WebAPI") == false)
                return;

            List<SpiderlyClass> currentProjectClasses = SpiderlyClassFactory.GetSpiderlyClasses(classes, referencedProjectEntitiesAndServices, spiderlyEnumNames);

            List<SpiderlyClass> customControllers = currentProjectClasses
                .Where(x => x.HasSpiderlyControllerAttribute())
                .ToList();

            List<SpiderlyClass> allEntities = referencedProjectEntitiesAndServices
                .Where(x => x.HasSpiderlyEntityAttribute())
                .ToList();

            List<SpiderlyClass> allDTOs = referencedProjectEntitiesAndServices
                .Where(x => x.HasSpiderlyDTOAttribute())
                .ToList();

            string namespaceValue = currentProjectClasses[0].Namespace;
            string basePartOfNamespace = Helpers.GetBasePartOfNamespace(namespaceValue);
            string appName = Helpers.GetAppName(namespaceValue);

            string result = $$"""
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using System.Data;
using Spiderly.Infrastructure;
using Spiderly.Shared.Constants;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Attributes;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Localization;
using Spiderly.Shared.DTO;
using {{appName}}.Business.Services;
{{string.Join("\n", ReferencedAssemblyAnalyzer.GetClassesUsings(allEntities))}}
{{string.Join("\n", ReferencedAssemblyAnalyzer.GetClassesUsings(allDTOs))}}

namespace {{basePartOfNamespace}}.Controllers
{
{{string.Join("\n\n", GetControllerClasses(allEntities, customControllers, config, nullableContext, context))}}
}
""";

            context.AddSpiderlyCSharpSource("BaseControllers.generated", result, nullableContext);
        }

        // NOTE: We intentionally use IServiceProvider here (service locator pattern).
        // Each controller resolves its entity services via GetRequiredService<T>() at runtime.
        // This keeps every generated base controller with the same simple constructor signature,
        // avoids computing per-controller service dependency graphs in the generator,
        // and means user-written controllers don't break when entity relationships change.
        // We can introduce breaking changes freely, so we can always refactor later if needed.
        public static List<string> GetControllerClasses(List<SpiderlyClass> allEntities, List<SpiderlyClass> customControllers, SpiderlyConfig config, NullableContextOptions nullableContext, SourceProductionContext context)
        {
            string routePrefix = config.Api.RoutePrefix;
            List<string> result = new();

            foreach (IGrouping<string?, SpiderlyClass> groupedControllerEntities in allEntities.GroupBy(x => x.ControllerName))
            {
                result.Add($$"""
{{GetControllerAttributes(groupedControllerEntities, customControllers, routePrefix)}}
    public class {{groupedControllerEntities.Key}}BaseController : SpiderlyBaseController
    {
        private readonly IApplicationDbContext _context;
        private readonly IServiceProvider _serviceProvider;
        private readonly IStringLocalizer _localizer;

        public {{groupedControllerEntities.Key}}BaseController(
            IApplicationDbContext context,
            IServiceProvider serviceProvider,
            IStringLocalizer localizer
        )
        {
            _context = context;
            _serviceProvider = serviceProvider;
            _localizer = localizer;
        }

{{string.Join("\n\n", GetControllerMethods(groupedControllerEntities.ToList(), allEntities, nullableContext, context))}}

    }
""");
            }

            return result;
        }

        private static string? GetControllerAttributes(IGrouping<string?, SpiderlyClass> groupedControllerEntities, List<SpiderlyClass> customControllers, string routePrefix)
        {
            if (customControllers.Any(x => x.BaseType == $"{groupedControllerEntities.Key}BaseController"))
                return null;

            return $$"""
    [ApiController]
    [Route("{{routePrefix}}/{{groupedControllerEntities.Key}}/[action]")]
""";
        }

        private static List<string> GetControllerMethods(List<SpiderlyClass> groupedControllerEntities, List<SpiderlyClass> allEntities, NullableContextOptions nullableContext, SourceProductionContext context)
        {
            List<string> result = new();

            foreach (SpiderlyClass controllerEntity in groupedControllerEntities)
            {
                if (controllerEntity.IsManyToMany())
                    continue;

                string entityRegion;
                try
                {
                    entityRegion = $$"""
        #region {{controllerEntity.Name}}

        #region Read

{{ControllerReadGenerator.GetReadMethods(controllerEntity, allEntities, nullableContext)}}

        #endregion

        #region Save

{{ControllerSaveGenerator.GetSaveMethods(controllerEntity, nullableContext)}}

        #endregion

        #region Delete

{{ControllerDeleteGenerator.GetDeleteMethods(controllerEntity, allEntities)}}

        #endregion

        #endregion
""";
                }
                catch (SpiderlyGenerationException ex)
                {
                    context.ReportDiagnostic(ex.Diagnostic);
                    continue;
                }

                result.Add(entityRegion);
            }

            return result;
        }
    }
}
