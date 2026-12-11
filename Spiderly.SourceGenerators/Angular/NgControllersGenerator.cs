using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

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

                string controllerUrlPath = GetControllerUrlPath(controllerClass, context);

                foreach (SpiderlyMethod controllerMethod in controllerClass.Methods)
                {
                    if (!IsEndpointMethod(controllerMethod))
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

                    if (methodParameters.Any(x => x.HasFromFormAttribute()) && methodParameters.Any(x => x.Type.Name == "IFormFile") == false)
                    {
                        result.Add(GetCustomFromFormControllerMethod(controllerMethod, controllerUrlPath, referencedDTOs, spiderlyEnumNames));
                    }
                    else
                    {
                        result.Add(GetCustomAngularControllerMethod(controllerMethod, controllerUrlPath, spiderlyEnumNames));
                    }
                }
            }

            foreach (SpiderlyClass entity in allEntities.Where(x => x.HasUIDoNotGenerateAttribute() == false))
            {
                result.Add(GetBaseAngularControllerMethods(entity, allEntities, alreadyAddedMethods));
            }

            return result;
        }

        private const string ControllerToken = @"\[controller\]";

        private static readonly Regex ReadableControllerRoute = new(
            $@"^/?api/(?<path>(?:{ControllerToken}|[A-Za-z0-9_.~-]+)(?:/(?:{ControllerToken}|[A-Za-z0-9_.~-]+))*)/\[action\]$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ControllerTokenRegex = new(ControllerToken, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// The part of a controller's URL between <c>apiUrl</c> and the method name, read from the
        /// controller's class-level <c>[Route]</c> template as ASP.NET Core reads it:
        /// <c>[Route("/api/Payment/Intesa/[action]")]</c> gives <c>Payment/Intesa</c>.
        /// The template drops its leading <c>api</c>, because <c>apiUrl</c> already holds it.
        /// <para>
        /// With no <c>[Route]</c>, the class name gives the URL, so <c>[Route("/api/[controller]/[action]")]</c>
        /// and no <c>[Route]</c> give the same URL. The class's own <c>[Route]</c> comes before a base class's
        /// in <see cref="SpiderlyClass.Attributes"/> (<c>ClassAnalyzer.GetAllAttributesOfTheClass</c>), so it wins.
        /// A template that <see cref="ReadableControllerRoute"/> does not match gives the class-name URL and reports SPIDERLY033.
        /// </para>
        /// </summary>
        private static string GetControllerUrlPath(SpiderlyClass controllerClass, SourceProductionContext context)
        {
            string controllerName = controllerClass.Name.Replace("Controller", "");

            SpiderlyAttribute? route = controllerClass.Attributes.FirstOrDefault(IsRouteAttribute);
            if (route == null)
                return controllerName;

            Match match = ReadableControllerRoute.Match(route.Value ?? string.Empty);
            if (!match.Success)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    SpiderlyDiagnostics.UnreadableControllerRoute,
                    controllerClass.Location ?? Location.None,
                    route.Value,
                    controllerClass.Name,
                    controllerName));

                return controllerName;
            }

            return ControllerTokenRegex.Replace(match.Groups["path"].Value, controllerName);
        }

        /// <summary>
        /// <c>[Route]</c>, <c>[RouteAttribute]</c>, and each of them with its namespace, such as <c>[Mvc.Route]</c>.
        /// </summary>
        private static bool IsRouteAttribute(SpiderlyAttribute attribute)
        {
            string name = attribute.Name.Substring(attribute.Name.LastIndexOf('.') + 1);
            return name == "Route" || name == "RouteAttribute";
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

        #region Custom Angular Controller Method

        private static string GetCustomAngularControllerMethod(SpiderlyMethod controllerMethod, string controllerUrlPath, ImmutableArray<string> spiderlyEnumNames)
        {
            string angularReturnType = AngularTypeMapper.GetAngularType(controllerMethod.ReturnType, spiderlyEnumNames);

            HttpTypeCodes httpType = GetHttpType(controllerMethod);

            Dictionary<string, string> inputParameters = controllerMethod.Parameters
                .ToDictionary(
                    x => x.Name,
                    x => AngularTypeMapper.GetAngularType(x.Type, spiderlyEnumNames)
                );

            string httpOptions = GetHttpOptions(controllerMethod, spiderlyEnumNames);

            return GetAngularControllerMethod(controllerMethod.Name, inputParameters, angularReturnType, httpType, controllerUrlPath, httpOptions);
        }

        private static string GetHttpOptions(SpiderlyMethod controllerMethod, ImmutableArray<string> spiderlyEnumNames)
        {
            if (AngularTypeMapper.GetAngularType(controllerMethod.ReturnType, spiderlyEnumNames) == "string")
                return Settings.HttpOptionsText;

            if (controllerMethod.ReturnType.Contains("IActionResult"))
                return Settings.HttpOptionsBlob;

            if (ShouldSkipSpinner(controllerMethod, spiderlyEnumNames))
                return Settings.HttpOptionsSkipSpinner;

            return Settings.HttpOptionsBase;
        }

        /// <summary>
        /// Decides whether a generated Angular method opts out of the global full-screen blocking spinner.
        /// The spinner exists for primary, user-initiated blocking operations (form load, save, delete);
        /// it must never black out the screen for frequent or background fetches.
        /// </summary>
        internal static bool ShouldSkipSpinner(SpiderlyMethod controllerMethod, ImmutableArray<string> spiderlyEnumNames)
        {
            // Explicit attributes always win over inference. [ShowSpinner] is the opt-back-in for the rare
            // case the auto-skip below gets wrong (a deliberately slow scalar GET); checked first so it also
            // overrides the read-shaped-DTO skip if a consumer insists.
            if (controllerMethod.Attributes.Any(attr => attr.Name == "ShowSpinner"))
                return false;

            // Explicit opt-out.
            if (controllerMethod.Attributes.Any(attr => attr.Name == "SkipSpinner"))
                return true;

            // Read-shaped DTOs fetched frequently (autocomplete, dropdown, table pagination, M2M).
            if (IsReadShapedDto(controllerMethod.ReturnType))
                return true;

            // A GET returning a bare scalar (count, flag, status, timestamp) is almost always a lightweight
            // or polled read; blacking out the whole screen for a single value is never what the caller wants.
            // Primary blocking loads return an entity/DTO, never a bare scalar, so the false-positive risk is
            // low. This is the case authors (and coding agents) most often forget to mark with [SkipSpinner],
            // so we infer it instead of relying on the attribute. ("string" is handled earlier as a text
            // response. A user-triggered operation that does real work is usually a POST, which keeps the
            // spinner; for the rare slow scalar GET that genuinely wants it, mark it [ShowSpinner].)
            if (controllerMethod.Attributes.Any(attr => attr.Name == "HttpGet") &&
                ReturnsBareScalar(controllerMethod.ReturnType, spiderlyEnumNames))
            {
                return true;
            }

            return false;
        }

        private static readonly HashSet<string> ReadShapedDtoNames = new()
        {
            "NamebookDTO", "CodebookDTO", "PaginatedResultDTO", "LazyLoadSelectedIdsResultDTO"
        };

        /// <summary>
        /// True when <paramref name="type"/>, after unwrapping async/MVC transport wrappers and any
        /// collection nesting, is EXACTLY one of the framework's read-shaped DTOs. Matched on the parsed
        /// outer <see cref="SpiderlyTypeRef.Name"/>, not <c>Raw.Contains(...)</c> — a user DTO that merely
        /// contains one of these names as a substring (e.g. <c>BrandNamebookDTO</c>) must not match.
        /// </summary>
        private static bool IsReadShapedDto(SpiderlyTypeRef? type)
        {
            while (type != null && (type.IsTransportWrapper || type.IsCollection))
                type = type.ElementType;

            return type != null && ReadShapedDtoNames.Contains(type.Name);
        }

        /// <summary>
        /// True when the return type resolves to a <b>single</b> numeric, boolean, or date value.
        /// A collection at any nesting level is not a bare scalar and must be excluded explicitly: for a
        /// wrapped collection like <c>Task&lt;List&lt;int&gt;&gt;</c> or <c>ActionResult&lt;List&lt;int&gt;&gt;</c>
        /// the outer wrapper node isn't itself a collection, so <see cref="AngularTypeMapper.GetAngularType"/>
        /// unwraps straight to the inner scalar ("number") instead of "number[]". We therefore walk the whole
        /// generic chain and bail on any collection node. DTOs resolve to their type name, so they never match.
        /// </summary>
        private static bool ReturnsBareScalar(string returnType, ImmutableArray<string> spiderlyEnumNames)
        {
            SpiderlyTypeRef? parsed = SpiderlyTypeRef.Parse(returnType);

            if (parsed == null)
                return false;

            // A collection anywhere in the chain (Task<List<int>>, ActionResult<int[]>, ValueTask<List<int>>, …)
            // is not a bare scalar — the outer wrapper hides it from GetAngularType's own collection handling.
            for (SpiderlyTypeRef? node = parsed; node != null; node = node.ElementType)
                if (node.IsCollection)
                    return false;

            string angularType = AngularTypeMapper.GetAngularType(returnType, spiderlyEnumNames);

            return angularType == "number" || angularType == "boolean" || angularType == "Date";
        }

        // ASP.NET Core excludes non-public and static methods from action discovery.
        internal static bool IsEndpointMethod(SpiderlyMethod controllerMethod) =>
            controllerMethod.IsPublicInstance
            && !controllerMethod.HasUIDoNotGenerateAttribute()
            && !controllerMethod.Attributes.Any(attr => attr.Name == "NonAction");

        internal static HttpTypeCodes GetHttpType(SpiderlyMethod controllerMethod)
        {
            if (controllerMethod.Attributes.Any(attr => attr.Name == "HttpGet"))
            {
                return HttpTypeCodes.Get;
            }
            else if (controllerMethod.Attributes.Any(attr => attr.Name == "HttpPost"))
            {
                return HttpTypeCodes.Post;
            }
            else if (controllerMethod.Attributes.Any(attr => attr.Name == "HttpPut"))
            {
                return HttpTypeCodes.Put;
            }
            else if (controllerMethod.Attributes.Any(attr => attr.Name == "HttpDelete"))
            {
                return HttpTypeCodes.Delete;
            }
            else
            {
                throw new NotImplementedException(
                    $"Controller action '{controllerMethod.Name}' has no HttpGet/HttpPost/HttpPut/HttpDelete attribute. " +
                    "Add one, or mark the method [NonAction] if it is not an endpoint.");
            }
        }

        private static string GetBaseAngularControllerMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities, HashSet<string> alreadyAddedMethods)
        {
            if (entity.IsManyToMany()) // A many-to-many entity gets no Angular controller.
                return null!; // Consumed via result.Add(...) in GetAngularHttpMethods, then string.Join'd — null is swallowed as "".

            return $$"""
{{GetBaseTableDataAngularControllerMethod(entity, alreadyAddedMethods)}}

{{GetBaseExportListToExcelAngularControllerMethod(entity, alreadyAddedMethods)}}

{{GetBaseGetListAngularControllerMethod(entity, alreadyAddedMethods)}}

{{GetBaseGetMainUIFormAngularControllerMethod(entity, alreadyAddedMethods)}}

{{GetBaseGetAngularControllerMethod(entity, alreadyAddedMethods)}}

{{GetBaseGetListForAutocompleteAngularControllerMethods(entity, alreadyAddedMethods)}}

{{GetBaseGetListForDropdownAngularControllerMethods(entity, alreadyAddedMethods)}}

{{string.Join("\n\n", GetBaseOrderedOneToManyAngularControllerMethods(entity, alreadyAddedMethods))}}

{{string.Join("\n\n", GetBaseManyToManyAngularControllerMethods(entity, allEntities, alreadyAddedMethods))}}

{{string.Join("\n\n", GetBaseComplexManyToManyListAngularControllerMethods(entity, allEntities, alreadyAddedMethods))}}

{{GetBaseSaveAngularControllerMethod(entity, alreadyAddedMethods)}}

{{string.Join("\n\n", GetBaseUploadBlobAngularControllerMethods(entity, alreadyAddedMethods))}}

{{string.Join("\n\n", GetBaseUploadEditorImageAngularControllerMethods(entity, alreadyAddedMethods))}}

{{GetBaseDeleteAngularControllerMethods(entity, alreadyAddedMethods)}}

{{GetBaseDeleteListAngularControllerMethods(entity, alreadyAddedMethods)}}

""";
        }

        private static string GetCustomFromFormControllerMethod(SpiderlyMethod controllerMethod, string controllerUrlPath, List<SpiderlyClass> DTOList, ImmutableArray<string> spiderlyEnumNames)
        {
            SpiderParameter parameter = controllerMethod.Parameters.Single();
            SpiderlyClass parameterType = DTOList.Where(x => x.Name == parameter.Type.Name).SingleOrDefault();
            string angularReturnType = AngularTypeMapper.GetAngularType(controllerMethod.ReturnType, spiderlyEnumNames);

            return $$"""
    {{controllerMethod.Name.FirstCharToLower()}} = (dto: {{Helpers.RemoveDtoSuffix(parameter.Type.Name)}}): Observable<{{angularReturnType}}> => {
        let formData = new FormData();
{{string.Join("\n", GetFormDataAppends(parameterType))}}
        return this.http.post(`${this.config.apiUrl}/{{controllerUrlPath}}/{{controllerMethod.Name}}`, formData, this.config.httpOptions);
    }
""";
        }

        private static List<string> GetFormDataAppends(SpiderlyClass dto)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in dto.Properties)
            {
                if (property.Type.Raw == "List<IFormFile>")
                {
                    result.Add($$"""
        dto.{{property.Name.FirstCharToLower()}}.forEach((file: File) => {
            formData.append('{{property.Name}}', file);
        });
""");
                }
                else if (property.Type.Name == "IFormFile")
                {
                    result.Add($$"""
        formData.append('{{property.Name}}', dto.{{property.Name.FirstCharToLower()}});
""");
                }
                else
                {
                    result.Add($$"""
        formData.append('{{property.Name}}', dto.{{property.Name.FirstCharToLower()}}.toString());
""");
                }

            }

            return result;
        }

        #endregion

        #region Generated Angular Controller Methods

        #region Ordered One To Many

        private static List<string> GetBaseOrderedOneToManyAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            List<string> result = new();

            List<SpiderlyProperty> uiOrderedOneToManyProperties = Helpers.GetUIOrderedOneToManyProperties(entity);

            foreach (SpiderlyProperty property in uiOrderedOneToManyProperties)
            {
                result.Add(GetBaseOrderedOneToManyAngularControllerMethod(property, entity, alreadyAddedMethods));
            }

            return result;
        }

        private static string GetBaseOrderedOneToManyAngularControllerMethod(SpiderlyProperty uiOrderedOneToManyProperty, SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"GetOrdered{uiOrderedOneToManyProperty.Name}For{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> getAndDeleteParameter = new Dictionary<string, string> { { "id", "number" } };

            return GetAngularControllerMethod(
                methodName, getAndDeleteParameter, $"{Helpers.ExtractTypeFromGenericType(uiOrderedOneToManyProperty.Type)}[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsBase
            );
        }

        #endregion

        #region Many To Many

        private static List<string> GetBaseManyToManyAngularControllerMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities, HashSet<string> alreadyAddedMethods)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.Properties)
            {
                if (property.IsMultiSelectControlType() ||
                    property.IsMultiAutocompleteControlType())
                {
                    result.Add(GetBaseManyToManyMultiControlTypesAngularControllerMethod(property, entity, alreadyAddedMethods));
                }
                else if (property.HasSimpleManyToManyTableLazyLoadAttribute())
                {
                    result.Add(GetBaseManyToManyTableDataAngularControllerMethod(property, entity, allEntities, alreadyAddedMethods));
                    result.Add(GetBaseManyToManyTableDataExportAngularControllerMethod(property, entity, alreadyAddedMethods));
                    result.Add(GetBaseSimpleManyToManyTableLazyLoadAngularControllerMethod(property, entity, alreadyAddedMethods));
                }
                else if (property.HasComplexManyToManyReadonlyTableAttribute())
                {
                    result.Add(GetBaseManyToManyTableDataAngularControllerMethod(property, entity, allEntities, alreadyAddedMethods));
                    result.Add(GetBaseManyToManyTableDataExportAngularControllerMethod(property, entity, alreadyAddedMethods));
                }
            }

            return result;
        }

        #region Simple Many To Many Table Lazy Load

        private static string GetBaseSimpleManyToManyTableLazyLoadAngularControllerMethod(SpiderlyProperty property, SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"LazyLoadSelected{property.Name}IdsFor{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "filterDTO", "Filter" } };

            return GetAngularControllerMethod(methodName, postAndPutParameter, "LazyLoadSelectedIdsResult", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsSkipSpinner);
        }

        private static string GetBaseManyToManyTableDataAngularControllerMethod(SpiderlyProperty property, SpiderlyClass entity, List<SpiderlyClass> entities, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"GetPaginated{property.Name}ListFor{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "filterDTO", "Filter" } };

            SpiderlyClass extractedEntity = Helpers.GetEntityByPropertyType(property, entities);

            return GetAngularControllerMethod(methodName, postAndPutParameter, $"PaginatedResult<{extractedEntity.Name}>", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsSkipSpinner);
        }

        private static string GetBaseManyToManyTableDataExportAngularControllerMethod(SpiderlyProperty property, SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Export{property.Name}ListToExcelFor{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "filterDTO", "Filter" } };

            return GetAngularControllerMethod(methodName, postAndPutParameter, "any", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsBlob);
        }

        #endregion

        #region Multi Control Types

        private static string GetBaseManyToManyMultiControlTypesAngularControllerMethod(SpiderlyProperty property, SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Get{property.Name}NamebookListFor{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> getAndDeleteParameter = new Dictionary<string, string> { { "id", "number" } };

            return GetAngularControllerMethod(
                methodName, getAndDeleteParameter, "Namebook[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsSkipSpinner
            );
        }

        #endregion

        #endregion

        #region Complex Many To Many List

        private static List<string> GetBaseComplexManyToManyListAngularControllerMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities, HashSet<string> alreadyAddedMethods)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetComplexManyToManyListProperties())
            {
                SpiderlyClass junctionEntity = allEntities.Single(x => x.Name == Helpers.ExtractTypeFromGenericType(property.Type));

                string methodName = $"GetDefault{property.Name}For{entity.Name}";

                if (alreadyAddedMethods.Contains(methodName))
                    continue;

                result.Add(GetAngularControllerMethod(
                    methodName, null, $"{junctionEntity.Name}[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsSkipSpinner
                ));
            }

            return result;
        }

        #endregion

        private static string? GetBaseDeleteAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            if (entity.IsReadonlyObject())
                return null;

            string methodName = $"Delete{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> getAndDeleteParameters = new Dictionary<string, string> { { "id", "number" } };

            return GetAngularControllerMethod(methodName, getAndDeleteParameters, "any", HttpTypeCodes.Delete, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static string? GetBaseDeleteListAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            if (entity.IsReadonlyObject())
                return null;

            string methodName = $"Delete{entity.Name}List";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "ids", "number[]" } };

            return GetAngularControllerMethod(methodName, postAndPutParameter, "any", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static List<string> GetBaseUploadBlobAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            List<string> result = new();

            List<SpiderlyProperty> blobProperies = Helpers.GetBlobProperties(entity.Properties);

            foreach (SpiderlyProperty property in blobProperies)
            {
                result.Add(GetBaseUploadBlobAngularControllerMethod(property, entity, alreadyAddedMethods));
            }

            return result;
        }

        private static string GetBaseUploadBlobAngularControllerMethod(SpiderlyProperty blobProperty, SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Upload{blobProperty.Name}For{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "file", "FormData" } };

            return GetAngularControllerMethod(methodName, postAndPutParameter, "string", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsText);
        }

        private static List<string> GetBaseUploadEditorImageAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            List<string> result = new();

            List<SpiderlyProperty> editorProperties = Helpers.GetEditorImageProperties(entity.Properties);

            foreach (SpiderlyProperty property in editorProperties)
            {
                string methodName = $"Upload{property.Name}ImageFor{entity.Name}";

                if (alreadyAddedMethods.Contains(methodName))
                    continue;

                Dictionary<string, string> postParameter = new Dictionary<string, string> { { "file", "FormData" } };

                result.Add(GetAngularControllerMethod(methodName, postParameter, "EditorImageUploadResult", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsBase));
            }

            return result;
        }

        private static string? GetBaseSaveAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            if (entity.IsReadonlyObject())
                return null;

            string methodName = $"Save{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "saveBodyDTO", $"{entity.Name}SaveBody" } };

            return GetAngularControllerMethod(methodName, postAndPutParameter, $"{entity.Name}SaveBody", HttpTypeCodes.Put, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static string GetBaseGetListForAutocompleteAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            StringBuilder sb = new();

            foreach (SpiderlyProperty property in entity.Properties)
            {
                if (property.ShouldGenerateAutocompleteControllerMethod())
                {
                    string methodName = $"Get{property.Name}AutocompleteListFor{entity.Name}";

                    if (alreadyAddedMethods.Contains(methodName))
                        continue;

                    Dictionary<string, string> getAndDeleteParameters = new()
                    {
                        { "limit", "number" },
                        { "filter", "string" },
                    };

                    sb.AppendLine(GetAngularControllerMethod(methodName, getAndDeleteParameters, "Namebook[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsSkipSpinner));
                }
            }

            return sb.ToString();
        }

        private static string GetBaseGetListForDropdownAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            StringBuilder sb = new();

            foreach (SpiderlyProperty property in entity.Properties)
            {
                if (property.ShouldGenerateDropdownControllerMethod())
                {
                    string methodName = $"Get{property.Name}DropdownListFor{entity.Name}";

                    if (alreadyAddedMethods.Contains(methodName))
                        continue;

                    Dictionary<string, string> getAndDeleteParameters = new();

                    sb.AppendLine(GetAngularControllerMethod(methodName, getAndDeleteParameters, "Namebook[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsSkipSpinner));
                }
            }

            return sb.ToString();
        }

        private static string? GetBaseGetMainUIFormAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Get{entity.Name}MainUIFormDTO";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> getAndDeleteParameters = new() { { "id", "number" } };

            return GetAngularControllerMethod(methodName, getAndDeleteParameters, returnType: $"{entity.Name}MainUIForm", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static string? GetBaseGetAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Get{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> getAndDeleteParameters = new() { { "id", "number" } };

            return GetAngularControllerMethod(methodName, getAndDeleteParameters, $"{entity.Name}", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static string? GetBaseGetListAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Get{entity.Name}List";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            return GetAngularControllerMethod(methodName, null, $"{entity.Name}[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static string? GetBaseExportListToExcelAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Export{entity.Name}ListToExcel";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "filterDTO", "Filter" } };

            return GetAngularControllerMethod(methodName, postAndPutParameter, "any", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsBlob);
        }

        private static string? GetBaseTableDataAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"GetPaginated{entity.Name}List";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "filterDTO", "Filter" } };

            return GetAngularControllerMethod(methodName, postAndPutParameter, $"PaginatedResult<{entity.Name}>", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsSkipSpinner);
        }

        #endregion

        #region Helpers

        private static string GetAngularControllerMethod(
            string methodName,
            Dictionary<string, string>? inputParameters,
            string returnType,
            HttpTypeCodes httpType,
            string controllerUrlPath,
            string httpOptions
        )
        {
            return $$"""
    {{methodName.FirstCharToLower()}} = ({{GetInputParameters(inputParameters)}}): Observable<{{returnType}}> => { 
{{GetGetAndDeleteParameters(inputParameters, httpType)}}
        return this.http.{{httpType.ToString().FirstCharToLower()}}{{GetReturnTypeAfterHttpType(returnType)}}(`${this.config.apiUrl}/{{controllerUrlPath}}/{{methodName}}${params}`{{GetPostAndPutParameters(inputParameters, httpType)}}{{httpOptions}});
    }
""";
        }

        private static string? GetInputParameters(Dictionary<string, string>? inputParameters)
        {
            if (inputParameters == null)
                return null;

            return string.Join(", ", inputParameters.Select(x => $"{x.Key}: {x.Value}"));
        }

        private static string? GetReturnTypeAfterHttpType(string returnType)
        {
            if (returnType == "string")
                return null;

            if (returnType == "any")
                return null;

            return $"<{returnType}>";
        }

        private static string GetGetAndDeleteParameters(Dictionary<string, string>? getAndDeleteParams, HttpTypeCodes httpType)
        {
            if (
                (httpType != HttpTypeCodes.Get && httpType != HttpTypeCodes.Delete) ||
                (getAndDeleteParams == null || getAndDeleteParams.Count == 0)
            )
            {
                return """
        const params = '';
""";
            }

            List<KeyValuePair<string, string>> nonNullableParams = getAndDeleteParams.Where(x => x.Value.EndsWith("null") == false).ToList();
            List<KeyValuePair<string, string>> nullableParams = getAndDeleteParams.Where(x => x.Value.EndsWith("null")).ToList();

            return $$"""
        let params = `?{{string.Join("&", nonNullableParams.Select(x => $"{x.Key}=${{{GetQueryParamValue(x)}}}"))}}`;

{{string.Join("\n", nullableParams.Select(x => $$"""
        if ({{x.Key}}) {
            params += `&{{x.Key}}=${{{GetQueryParamValue(x)}}}`;
        }
"""))}}
""";
        }

        /// <summary>
        /// The expression that puts a query param's value on the wire. A <c>Date</c> goes in its ISO 8601 form,
        /// which ASP.NET's model binder reads as a <c>DateTime</c>. Its <c>toString()</c> form, which plain
        /// interpolation sends, makes the binder answer 400 (spiderly#395).
        /// <para>
        /// A <c>DateTime?</c> param is a plain <c>Date</c> too, and the generated app's TypeScript is not strict,
        /// so a caller can pass null. <c>?.</c> sends that null as text the binder refuses, as a null of any other
        /// type goes. An omitted optional param is spiderly#392.
        /// </para>
        /// </summary>
        private static string GetQueryParamValue(KeyValuePair<string, string> param)
            => param.Value == "Date" ? $"{param.Key}?.toISOString()" : param.Key;

        private static string? GetPostAndPutParameters(Dictionary<string, string>? postAndPutParameter, HttpTypeCodes httpType)
        {
            if (httpType != HttpTypeCodes.Post && httpType != HttpTypeCodes.Put)
                return null;

            if (postAndPutParameter == null || postAndPutParameter.Count == 0)
                return ", {}";

            return $", {string.Join(", ", postAndPutParameter.Select(p => p.Key))}";
        }

        #endregion
    }
}
