using System;
using System.IO;
using RevitCliBridge.HandlerSupport;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class OutputFileTests
    {
        [Theory]
        [InlineData("C:\\out\\view.png", "png")]
        [InlineData("C:\\out\\view.bmp", "bmp")]
        [InlineData("C:\\out\\view.jpg", "jpeg")]
        [InlineData("C:\\out\\view.jpeg", "jpeg")]
        [InlineData("C:\\out\\view.tif", "tiff")]
        [InlineData("C:\\out\\view.tiff", "tiff")]
        [InlineData("C:\\out\\view.tga", "targa")]
        [InlineData("C:\\out\\VIEW.JPG", "jpeg")]
        public void DeriveFileType_MapsEveryExportExtension(string path, string expected)
        {
            Assert.Equal(expected, OutputFile.DeriveFileType(path));
        }

        [Theory]
        [InlineData("C:\\out\\view.gif")]
        [InlineData("C:\\out\\view.pdf")]
        [InlineData("C:\\out\\view")]
        public void DeriveFileType_ReturnsNullWhenNoMappingExists(string path)
        {
            Assert.Null(OutputFile.DeriveFileType(path));
        }

        [Theory]
        [InlineData("C:\\out\\view.png", "png")]
        [InlineData("C:\\out\\view.jpeg", "jpeg")]
        [InlineData("C:\\out\\VIEW.JPG", "jpeg")]
        [InlineData("C:\\out\\x2noext", "png")]
        public void TypeMismatchError_IsNullWhenTheDeclaredTypeAgreesOrThePathHasNoExtension(string path, string fileType)
        {
            Assert.Null(OutputFile.TypeMismatchError(path, fileType));
        }

        [Fact]
        public void TypeMismatchError_NamesTheRequiredExtensionAndTheDeclaredType()
        {
            var message = OutputFile.TypeMismatchError("C:\\out\\a2.jpg", "png");
            Assert.Contains("Parameter 'output_path' must end in .png for file_type png.", message);
            Assert.Contains("a2.jpg", message);
        }

        [Fact]
        public void TypeMismatchError_ListsEveryExtensionOfTheDeclaredType()
        {
            var message = OutputFile.TypeMismatchError("C:\\out\\a3.png", "jpeg");
            Assert.Contains("must end in .jpg or .jpeg for file_type jpeg.", message);
        }

        [Fact]
        public void TypeMismatchError_RefusesAnExtensionThatMapsToNoFileType()
        {
            var message = OutputFile.TypeMismatchError("C:\\out\\view.gif", "png");
            Assert.Contains("must end in .png for file_type png.", message);
            Assert.Contains("view.gif", message);
        }

        [Theory]
        [InlineData("C:\\out\\a.jpeg", "jpeg", "C:\\out\\a.jpg")]
        [InlineData("C:\\out\\a.tiff", "tiff", "C:\\out\\a.tif")]
        [InlineData("C:\\out\\x2noext", "png", "C:\\out\\x2noext.png")]
        [InlineData("C:\\out\\a.jpg", "jpeg", "C:\\out\\a.jpg")]
        [InlineData("C:\\out\\A.JPG", "jpeg", "C:\\out\\A.JPG")]
        [InlineData("C:\\out\\a.png", "png", "C:\\out\\a.png")]
        public void CanonicalPath_NamesTheFileAsRevitWritesIt(string path, string fileType, string expected)
        {
            Assert.Equal(expected, OutputFile.CanonicalPath(path, fileType));
        }

        [Fact]
        public void NoMappingError_NamesThePath_AndTheDeclaredSet()
        {
            var message = OutputFile.NoMappingError("C:\\out\\view.gif");
            Assert.Contains("view.gif", message);
            Assert.Contains("png, bmp, jpeg, tiff or targa", message);
        }

        [Fact]
        public void IsWritten_IsTrueOnlyForAnExistingNonEmptyFile()
        {
            var path = Path.Combine(Path.GetTempPath(), $"c7-{Guid.NewGuid():N}.png");
            try
            {
                Assert.False(OutputFile.IsWritten(path));
                File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
                Assert.True(OutputFile.IsWritten(path));
                File.WriteAllBytes(path, Array.Empty<byte>());
                Assert.False(OutputFile.IsWritten(path));
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void MissingError_NamesThePath()
        {
            var message = OutputFile.MissingError("C:\\out\\view.png");
            Assert.Contains("view.png", message);
            Assert.Contains("no file was written", message);
        }
    }
}
