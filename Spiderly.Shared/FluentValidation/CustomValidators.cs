using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Spiderly.Shared.FluentValidation
{

    /// <summary>
    /// Plain checks a hand-written rule can pass to <c>Must()</c>.
    /// A rule the generator emits is a <c>PropertyValidator</c> with a rule-builder extension in this
    /// namespace, as <see cref="NoConsecutiveDotsValidator{T}"/> is: the generated file already has the
    /// <c>using</c>, and the validator carries its own message. Emitting one also needs a rule part in
    /// <c>FluentValidationGenerator</c>. The generator only supports property rules (<c>x => x.Name</c>),
    /// not whole-DTO ones (<c>x => x</c>).
    /// </summary>
    public static class CustomValidators
    {
        public static bool NotHaveWhiteSpace(string input)
        {
            return !input.Any(x => char.IsWhiteSpace(x));
        }
    }
}
