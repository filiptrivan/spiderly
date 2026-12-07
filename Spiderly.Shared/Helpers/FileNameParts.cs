using Spiderly.Shared.Exceptions;
using System.ComponentModel;

namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// Reads the parts of a stored file name: the object id before its first <c>-</c>, and the extension after its last <c>.</c>.
    /// </summary>
    public static class FileNameParts
    {
        public static ID GetObjectIdFromFileName<ID>(string fileName) where ID : struct
        {
            List<string> parts = fileName.Split('-').ToList();

            if (parts.Count < 2)
                throw new SecurityViolationException($"Invalid file name format ({fileName}).");

            string idPart = parts[0];

            // Try to convert the string part to the specified struct type
            if (TypeDescriptor.GetConverter(typeof(ID)).IsValid(idPart))
                return (ID)TypeDescriptor.GetConverter(typeof(ID)).ConvertFromString(idPart)!; // Non-null: IsValid guarantees the conversion succeeds, and ID is a struct

            throw new InvalidCastException($"Cannot convert '{idPart}' to {typeof(ID)}. Id part can't be null, for new objects it should be 0.");
        }

        public static string GetFileExtensionFromFileName(string fileName)
        {
            List<string> parts = fileName.Split('.').ToList();

            if (parts.Count < 2) // It could be only 2, it's not the same validation as spliting with '-'
                throw new SecurityViolationException($"Invalid file name format ({fileName}).");

            return parts.Last(); // The file could be .abc.png
        }
    }
}
