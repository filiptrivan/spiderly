using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Spiderly.SourceGenerators.Angular
{
    internal static class NgControllerActionMethodGenerator
    {
        /// <summary>
        /// The generated Angular method of one controller action. A <c>[FromForm]</c> DTO with no
        /// <c>IFormFile</c> parameter goes as <c>FormData</c>; any other action goes through <see cref="NgApiMethodGenerator"/>.
        /// </summary>
        internal static string Write(SpiderlyMethod controllerMethod, string controllerUrlPath, List<SpiderlyClass> referencedDTOs, ImmutableArray<string> spiderlyEnumNames)
        {
            // Non-null for a controller enrolled from syntax: see NgControllersGenerator.GetAngularHttpMethods.
            List<SpiderParameter> methodParameters = controllerMethod.Parameters!;

            if (methodParameters.Any(x => x.HasFromFormAttribute()) && methodParameters.Any(x => x.Type.Name == "IFormFile") == false)
                return GetCustomFromFormControllerMethod(controllerMethod, controllerUrlPath, referencedDTOs, spiderlyEnumNames);

            return GetCustomAngularControllerMethod(controllerMethod, controllerUrlPath, spiderlyEnumNames);
        }

        private static string GetCustomAngularControllerMethod(SpiderlyMethod controllerMethod, string controllerUrlPath, ImmutableArray<string> spiderlyEnumNames)
        {
            string angularReturnType = AngularTypeMapper.GetAngularType(controllerMethod.ReturnType, spiderlyEnumNames);

            HttpTypeCodes httpType = NgControllerActionPolicy.GetHttpType(controllerMethod);

            Dictionary<string, string> inputParameters = controllerMethod.Parameters
                .ToDictionary(
                    x => x.Name,
                    x => AngularTypeMapper.GetAngularType(x.Type, spiderlyEnumNames)
                );

            string httpOptions = NgControllerActionPolicy.GetHttpOptions(controllerMethod, spiderlyEnumNames);

            return NgApiMethodGenerator.Write(controllerMethod.Name, inputParameters, angularReturnType, httpType, controllerUrlPath, httpOptions);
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
    }
}
