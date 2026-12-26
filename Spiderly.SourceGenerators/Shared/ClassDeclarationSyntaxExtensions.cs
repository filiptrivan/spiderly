using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Reads a class declaration's modifiers and base type off its syntax.
    /// </summary>
    public static class ClassDeclarationSyntaxExtensions
    {
        public static bool IsAbstract(this ClassDeclarationSyntax c)
        {
            return c.Modifiers.Any(x => x.Text == "abstract");
        }

        public static bool IsPartial(this ClassDeclarationSyntax c)
        {
            return c.Modifiers.Any(x => x.Text == "partial");
        }

        public static string? GetBaseType(this ClassDeclarationSyntax c)
        {
            TypeSyntax? baseType = c.BaseList?.Types.FirstOrDefault()?.Type; //BaseClass<long>

            if (baseType != null)
                return baseType.ToString();

            return null; // FT: many to many doesn't have base class
        }
    }
}
