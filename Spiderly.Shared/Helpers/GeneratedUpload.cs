using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Localization;
using Spiderly.Shared.Exceptions;

namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// The steps a generated upload runs on its posted file: the file checks and the image optimize.
    /// Each refusal is an HTTP 422 at <see cref="UploadedFileFieldPointer"/>.
    /// </summary>
    public static class GeneratedUpload
    {
        /// <summary>
        /// The field error key of the file a generated upload receives: a JSON Pointer to its multipart
        /// field, <c>file</c>, as RFC 9457 points a field error at its place in the request.
        /// </summary>
        public const string UploadedFileFieldPointer = "/file";

        /// <summary>
        /// Runs a generated upload's file attributes on the posted file: its size against
        /// <paramref name="maxFileSize"/>, then its declared type against <paramref name="allowedMimeTypes"/> and
        /// its content against the declared type (<see cref="FileContentChecks.ValidateFileSignature"/>). A refusal throws
        /// <see cref="SpiderlyValidationException"/> with the message under <see cref="UploadedFileFieldPointer"/>,
        /// an HTTP 422, so a dry run and a real upload refuse a file with one answer, at its field.
        /// <see cref="FileContentChecks.ValidateFileSize"/> and <see cref="FileContentChecks.ValidateFileSignature"/> keep their
        /// <see cref="BusinessException"/> for an app's own upload code.
        /// </summary>
        public static Task ValidateUploadedFile(
            IFormFile file,
            int maxFileSize,
            IReadOnlyCollection<string> allowedMimeTypes,
            IStringLocalizer? localizer = null)
        {
            return RefuseAtUploadedFile(async () =>
            {
                FileContentChecks.ValidateFileSize(file.Length, maxFileSize, localizer);

                using (Stream content = file.OpenReadStream())
                {
                    await FileContentChecks.ValidateFileSignature(content, file.ContentType, allowedMimeTypes, localizer);
                }
            });
        }

        /// <summary>
        /// Runs a generated upload's <c>[ImageWidth]</c> and <c>[ImageHeight]</c> on the posted image
        /// (<see cref="ImageProcessing.ValidateImageDimensions"/>). A refusal is a 422 at <see cref="UploadedFileFieldPointer"/>,
        /// as <see cref="ValidateUploadedFile"/>'s is.
        /// </summary>
        public static Task ValidateUploadedImageDimensions(
            Stream imageStream,
            int width = 0,
            int height = 0,
            IStringLocalizer? localizer = null)
        {
            return RefuseAtUploadedFile(() => ImageProcessing.ValidateImageDimensions(imageStream, width, height, localizer));
        }

        /// <summary>
        /// Optimizes a generated upload's posted image (<see cref="ImageProcessing.OptimizeImage"/>). An image that cannot be
        /// read is a 422 at <see cref="UploadedFileFieldPointer"/>, as <see cref="ValidateUploadedFile"/>'s is.
        /// </summary>
        public static Task<byte[]> OptimizeUploadedImage(Stream imageStream, IStringLocalizer? localizer = null)
        {
            return RefuseAtUploadedFile(() => ImageProcessing.OptimizeImage(imageStream, localizer: localizer));
        }

        /// <summary>
        /// Optimizes a generated editor upload's posted image (<see cref="ImageProcessing.OptimizeImageWithDimensions"/>). An image
        /// that cannot be read is a 422 at <see cref="UploadedFileFieldPointer"/>, as <see cref="ValidateUploadedFile"/>'s is.
        /// </summary>
        public static Task<(byte[] Bytes, int Width, int Height)> OptimizeUploadedImageWithDimensions(
            Stream imageStream,
            IStringLocalizer? localizer = null)
        {
            return RefuseAtUploadedFile(() => ImageProcessing.OptimizeImageWithDimensions(imageStream, localizer: localizer));
        }

        private static Task RefuseAtUploadedFile(Func<Task> check)
        {
            return RefuseAtUploadedFile(async () =>
            {
                await check();
                return true;
            });
        }

        private static async Task<T> RefuseAtUploadedFile<T>(Func<Task<T>> step)
        {
            try
            {
                return await step();
            }
            catch (BusinessException ex)
            {
                throw new SpiderlyValidationException(new Dictionary<string, string[]>
                {
                    [UploadedFileFieldPointer] = [ex.Message],
                });
            }
        }
    }
}
