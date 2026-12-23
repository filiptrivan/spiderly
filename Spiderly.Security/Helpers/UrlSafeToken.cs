using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;

namespace Spiderly.Security.Helpers
{
    /// <summary>
    /// Random tokens that are safe in a URL, a cookie or a query string: base64url, with no padding.
    /// </summary>
    internal static class UrlSafeToken
    {
        /// <summary>
        /// A new random token of <paramref name="byteLength"/> bytes. The default of 32 bytes takes about
        /// 1.84 x 10^60 years to guess at one billion guesses per second.
        /// </summary>
        public static string New(int byteLength = 32) => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(byteLength));
    }
}
