using System.Text;
using System.Text.Json;

namespace Spiderly.Shared.Exceptions
{
    /// <summary>
    /// Builds the JSON Pointers (RFC 6901) that key <see cref="FieldErrors"/>. A segment is a C# property
    /// name written as the request body names it (camelCase, the ASP.NET Core default), or a list index.
    /// The empty pointer is the whole body.
    /// </summary>
    public static class JsonPointer
    {
        /// <summary>
        /// The pointer to the property <paramref name="propertyName"/> of the object at <paramref name="pointer"/>:
        /// <c>Child("/itemDTO", "Code")</c> is <c>/itemDTO/code</c>.
        /// </summary>
        public static string Child(string pointer, string propertyName) =>
            $"{pointer}/{Escape(JsonNamingPolicy.CamelCase.ConvertName(propertyName))}";

        /// <summary>
        /// The pointer to item <paramref name="index"/> of the list at <paramref name="pointer"/>:
        /// <c>Child("/items", 2)</c> is <c>/items/2</c>.
        /// </summary>
        public static string Child(string pointer, int index) => $"{pointer}/{index}";

        /// <summary>
        /// Turns a FluentValidation property path into a pointer:
        /// <c>OrderedItemsSaveBodyDTO[2].ItemDTO.Code</c> is <c>/orderedItemsSaveBodyDTO/2/itemDTO/code</c>.
        /// An empty path (a rule on the whole object) is the empty pointer.
        /// </summary>
        public static string FromPropertyPath(string propertyPath)
        {
            if (string.IsNullOrEmpty(propertyPath))
                return "";

            StringBuilder pointer = new();

            foreach (string member in propertyPath.Split('.'))
            {
                int bracket = member.IndexOf('[');
                string name = bracket < 0 ? member : member.Substring(0, bracket);

                if (name.Length > 0)
                    pointer.Append(Child("", name));

                while (bracket >= 0)
                {
                    int close = member.IndexOf(']', bracket);
                    pointer.Append('/').Append(Escape(member.Substring(bracket + 1, close - bracket - 1)));
                    bracket = member.IndexOf('[', close);
                }
            }

            return pointer.ToString();
        }

        private static string Escape(string segment) => segment.Replace("~", "~0").Replace("/", "~1");
    }
}
