using System;
using System.IO;
using System.Text;
using Spiderly.Shared.Helpers;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Pins the bytes <see cref="Helper.WriteToFile"/> leaves on disk: the data then <see cref="Environment.NewLine"/>,
    /// UTF-8 with no BOM, overwriting the file. A null <c>data</c> writes no file. The writer is disposed with a
    /// <c>using</c> declaration, so a write that throws does not hold the file open; that path needs a write
    /// failure, which a unit test cannot force without a seam, so it is checked by reading the code.
    /// </summary>
    public class WriteToFileTests
    {
        [Fact]
        public void Writes_the_data_then_a_newline_as_utf8_without_bom_and_overwrites()
        {
            string folder = Directory.CreateTempSubdirectory("spiderly-writetofile-").FullName;
            try
            {
                string path = Path.Combine(folder, "out.txt");
                File.WriteAllText(path, "previous content that is longer than the new one");

                Helper.WriteToFile("héllo", path);

                byte[] expected = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
                    .GetBytes("héllo" + Environment.NewLine);
                Assert.Equal(expected, File.ReadAllBytes(path));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Fact]
        public void Null_data_writes_no_file()
        {
            string folder = Directory.CreateTempSubdirectory("spiderly-writetofile-").FullName;
            try
            {
                string path = Path.Combine(folder, "out.txt");

                Helper.WriteToFile(null!, path);

                Assert.False(File.Exists(path));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
