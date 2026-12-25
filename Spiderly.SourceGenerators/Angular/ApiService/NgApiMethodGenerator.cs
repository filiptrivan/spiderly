using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Angular
{
    /// <summary>
    /// Writes one method of the generated Angular <c>ApiGeneratedService</c>: its signature, its query
    /// params and the <c>HttpClient</c> call to <c>apiUrl/{controllerUrlPath}/{methodName}</c>.
    /// </summary>
    internal static class NgApiMethodGenerator
    {
        internal static string Write(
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
    }
}
