using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;

namespace Spiderly.SourceGenerators.Angular
{
    /// <summary>
    /// This generator produces an Angular `ApiService` (`{your-app-name}\Frontend\src\app\business\services\api\api.service.generated.ts`)
    /// containing strongly-typed methods for interacting with your .NET Web API controllers.
    /// It analyzes C# controller classes (within the '.Controllers' namespace) and referenced entity and DTO classes
    /// to create corresponding Angular `HttpClient` calls.
    /// </summary>
    [Generator]
    public class NgControllersGenerator : IIncrementalGenerator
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
                new List<ClassCategoryCodes> { ClassCategoryCodes.Entities, ClassCategoryCodes.DTO });

            var combinedWithEnums = combined.Combine(PipelineFactory.GetSpiderlyEnumNamesProvider(context.SyntaxProvider));

            context.RegisterSafeImplementationSourceOutput(combinedWithEnums, static (spc, source) =>
            {
                var (combinedSource, enumNames) = source;
                var (classesAndEntitiesAndPath, config) = combinedSource;
                var (classesAndEntities, callingPath) = classesAndEntitiesAndPath;
                var (classes, referencedClasses) = classesAndEntities;

                Execute(classes, referencedClasses, enumNames, callingPath, config, spc);
            });
        }

        private static void Execute(IList<ClassDeclarationSyntax> classes, List<SpiderlyClass> referencedProjectClasses, ImmutableArray<string> spiderlyEnumNames, string callingProjectDirectory, SpiderlyConfig config, SourceProductionContext context)
        {
            if (classes.Count == 0)
                return;

            if (!config.IsGeneratorEnabled(nameof(NgControllersGenerator)))
                return;

            if (callingProjectDirectory.Contains(".WebAPI") == false)
                return;

            // ...\Backend\PlayertyLoyals.Business -> ...\Frontend\src\app\business\services\api\api.service.generated.ts
            string rootPath = callingProjectDirectory.GetRootPath();
            string outputPath = Path.Combine(rootPath, "Frontend", "src", "app", "business", "services", "api", "api.service.generated.ts");

            List<SpiderlyClass> currentProjectClasses = SpiderlyClassFactory.GetSpiderlyClasses(classes, referencedProjectClasses, spiderlyEnumNames);

            List<SpiderlyClass> controllerClasses = currentProjectClasses
                .Where(x => x.HasSpiderlyControllerAttribute())
                .ToList();

            List<SpiderlyClass> referencedDTOs = referencedProjectClasses
                .Where(x => x.HasSpiderlyDTOAttribute())
                .ToList();

            // ControllerName is documented nullable on SpiderlyClass ("set only for controller classes"), but
            // these entity classes are reconstructed by ReferencedAssemblyAnalyzer, which always populates it
            // (falls back to the type name when no [Controller] attribute is present) — never null on this
            // path. The `entity.ControllerName!` uses in the Get*AngularControllerMethod helpers below rely on this.
            List<SpiderlyClass> allEntities = referencedProjectClasses
                .Where(x => x.HasSpiderlyEntityAttribute())
                .ToList();

            HashSet<string> knownTsTypes = new(
                referencedDTOs.Select(d => Helpers.RemoveDtoSuffix(d.Name))
                    .Concat(allEntities.Select(e => e.Name))
                    .Concat(Helpers.BaseClassNames));

            string result = $$"""
{{string.Join("\n", GetImports(referencedDTOs))}}

@Injectable({
    providedIn: 'root'
})
export class ApiGeneratedService extends ApiSecurityService {

    constructor(
        protected override http: HttpClient,
        protected override config: ConfigService
    ) {
        super(http, config);
    }

{{string.Join("\n\n", GetAngularHttpMethods(controllerClasses, allEntities, referencedDTOs, knownTsTypes, spiderlyEnumNames, context))}}

}
""";

            SpiderlyTypeScriptEmission.WriteSpiderlyTypeScriptFile(outputPath, result, nameof(NgControllersGenerator), "the [SpiderlyController] classes, and the [SpiderlyEntity] classes for the CRUD methods");
        }

        private static List<string> GetAngularHttpMethods(List<SpiderlyClass> controllerClasses, List<SpiderlyClass> allEntities, List<SpiderlyClass> referencedDTOs, HashSet<string> knownTsTypes, ImmutableArray<string> spiderlyEnumNames, SourceProductionContext context)
        {
            List<string> result = new();
            // Methods already defined in ApiSecurityService (Angular). Keep this list in sync
            // with ApiSecurityService whenever methods are added to or removed from SecurityBaseController.
            HashSet<string> alreadyAddedMethods = new()
            {
                "SendLoginVerificationEmail",
                "Login",
                "LoginWithCookies",
                "Logout",
                "LogoutWithCookies",
                "RefreshTokenWithHeaders",
                "RefreshTokenWithCookies",
                "GetCurrentUserBase",
                "GetCurrentUserPermissionCodes",
            };

            foreach (SpiderlyClass controllerClass in controllerClasses)
            {
                if (controllerClass.HasUIDoNotGenerateAttribute())
                    continue;

                string controllerUrlPath = NgControllerRoute.GetUrlPath(controllerClass, context);

                foreach (SpiderlyMethod controllerMethod in controllerClass.Methods)
                {
                    if (!ControllerActionPolicy.IsEndpointMethod(controllerMethod))
                        continue;

                    if (!alreadyAddedMethods.Add(controllerMethod.Name))
                        continue;

                    // ReturnType is a non-null string (SpiderlyMethod.ReturnType), so SpiderlyTypeRef.Parse
                    // never returns null here — unlike the implicit string->SpiderlyTypeRef? conversion,
                    // an explicit Parse call lets us assert that with '!' instead of widening the parameter.
                    ValidateControllerType(context, "return", SpiderlyTypeRef.Parse(controllerMethod.ReturnType)!, controllerClass.Name, controllerMethod.Name, knownTsTypes, spiderlyEnumNames, controllerMethod.Location);

                    // Controllers are enrolled from syntax (ClassCategoryCodes.Controllers), and only the
                    // referenced-assembly path leaves Parameters unset — so it is populated here.
                    List<SpiderParameter> methodParameters = controllerMethod.Parameters!;

                    foreach (SpiderParameter parameter in methodParameters)
                        ValidateControllerType(context, $"parameter '{parameter.Name}'", parameter.Type, controllerClass.Name, controllerMethod.Name, knownTsTypes, spiderlyEnumNames, controllerMethod.Location);

                    result.Add(NgControllerActionMethods.Write(controllerMethod, controllerUrlPath, referencedDTOs, spiderlyEnumNames));
                }
            }

            foreach (SpiderlyClass entity in allEntities.Where(x => x.HasUIDoNotGenerateAttribute() == false))
            {
                result.Add(NgEntityCrudApiMethods.Write(entity, allEntities, alreadyAddedMethods));
            }

            return result;
        }

        /// <summary>
        /// Reports SPIDERLY001 if <paramref name="type"/> is a custom class that won't resolve to a known
        /// TypeScript type in the generated Angular client (i.e. not a primitive, enum, discovered DTO, or discovered entity).
        /// </summary>
        private static void ValidateControllerType(
            SourceProductionContext context,
            string kind,
            SpiderlyTypeRef type,
            string controllerName,
            string methodName,
            HashSet<string> knownTsTypes,
            ImmutableArray<string> spiderlyEnumNames,
            Location? location) // Null for methods reconstructed from referenced assemblies; already guarded below via '?? Location.None'.
        {
            if (type.Raw.IsBaseDataType()
                || type.Raw == "Task"
                || type.Raw == "void"
                || type.Raw.Contains("ActionResult")
                || type.Raw.Contains("IFormFile")
                || type.Raw.IsEnum(spiderlyEnumNames))
                return;

            string? target = AngularTypeMapper.GetValidationTargetSymbol(type, spiderlyEnumNames);

            // Unresolvable symbol: report nothing rather than raise SPIDERLY001 on a type we can't name.
            // Spelled out rather than string.IsNullOrEmpty so the null-state narrows — netstandard2.0's
            // reference assembly carries no [NotNullWhen] annotation on it.
            if (target == null || target.Length == 0)
                return;

            if (AngularTypeMapper.IsKnownTsScalar(target) || target.IsEnum(spiderlyEnumNames) || knownTsTypes.Contains(target))
                return;

            context.ReportDiagnostic(Diagnostic.Create(
                SpiderlyDiagnostics.UnresolvableControllerType,
                location ?? Location.None,
                kind,
                type.Raw,
                controllerName,
                methodName));
        }

        private static List<string> GetImports(List<SpiderlyClass> DTOs)
        {
            List<string> result = new();

            result.Add($$"""
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiSecurityService, Filter, PaginatedResult, Namebook, Codebook, LazyLoadSelectedIdsResult, VerificationTokenRequest, AuthResult, AuthResultWithCookies, ExternalProvider, Login, SendLoginVerificationEmailResult, EditorImageUploadResult } from 'spiderly';
import { ConfigService } from '../config.service';
""");

            foreach (SpiderlyClass DTO in DTOs)
            {
                string[] projectNameHelper = DTO.Namespace.Split('.');
                string projectName = projectNameHelper[projectNameHelper.Length - 2];

                if (projectName == "Security")
                    continue;

                string ngType = Helpers.RemoveDtoSuffix(DTO.Name);

                if (Helpers.BaseClassNames.Contains(ngType))
                    continue;

                result.Add($$"""
import { {{ngType}} } from '../../entities/entities.generated';
""");
            }

            return result;
        }
    }
}
