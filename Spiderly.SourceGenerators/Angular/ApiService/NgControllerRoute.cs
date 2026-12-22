using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Linq;
using System.Text.RegularExpressions;

namespace Spiderly.SourceGenerators.Angular
{
    internal static class NgControllerRoute
    {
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
        internal static string GetUrlPath(SpiderlyClass controllerClass, SourceProductionContext context)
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
    }
}
