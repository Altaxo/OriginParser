using System;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Altaxo.Serialization.Origin
{
    public class TestFileDumper
    {
        [Fact]
        public void DumpTestFilesWithOriginOpjuParser()
        {
            var path = AppDomain.CurrentDomain.BaseDirectory;

            // Search each of the parent directories to find the directory containing a csproj file, which is assumed to be the root of the project.
            while (path != null && !Directory.GetFiles(path, "*.csproj").Any())
            {
                path = Directory.GetParent(path)?.FullName;
            }

            path = Path.Combine(path, "Serialization", "Origin", "TestFiles", "4.3683");

            var dir = new DirectoryInfo(path);
            var files = dir.GetFiles("*.opju", SearchOption.AllDirectories);

            var failedFiles = new StringBuilder();

            foreach (var file in files)
            {
                try
                {

                    using var stream = file.OpenRead();
                    var parser = new OriginOpjuParser(stream);
                    var dumpPath = Path.Combine(file.DirectoryName, Path.GetFileNameWithoutExtension(file.Name) + ".olddump");
                    using (var fileWriter = new StreamWriter(dumpPath, false, Encoding.UTF8))
                    {
                        foreach (var record in parser.Records)
                        {
                            record.Dump(fileWriter);
                        }
                    }

                    var descriptionPath = Path.Combine(file.DirectoryName, Path.GetFileNameWithoutExtension(file.Name) + ".txt");
                    Assert.True(File.Exists(descriptionPath), $"Description file '{descriptionPath}' does not exist.");
                }
                catch (Exception ex)
                {
                    failedFiles.AppendLine($"Error processing file '{file.FullName}': {ex.Message}");
                }
            }
            if (failedFiles.Length > 0)
            {
                throw new Exception($"The following files failed to process:\n{failedFiles}");
            }
        }


        [Fact]
        public void DumpTestFilesWithOriginOpjuRecordParser()
        {
            var path = AppDomain.CurrentDomain.BaseDirectory;

            // Search each of the parent directories to find the directory containing a csproj file, which is assumed to be the root of the project.
            while (path != null && !Directory.GetFiles(path, "*.csproj").Any())
            {
                path = Directory.GetParent(path)?.FullName;
            }

            path = Path.Combine(path, "Serialization", "Origin", "TestFiles", "4.3683");

            var dir = new DirectoryInfo(path);
            var files = dir.GetFiles("*.opju", SearchOption.AllDirectories);

            var failedFiles = new StringBuilder();

            foreach (var file in files)
            {
                try
                {

                    using var stream = file.OpenRead();
                    var parser = new OriginOpjuRecordParser();
                    parser.ParseIntoRecords(stream);
                    var dumpPath = Path.Combine(file.DirectoryName, Path.GetFileNameWithoutExtension(file.Name) + ".dump");

                    using (var fileWriter = new StreamWriter(dumpPath, false, Encoding.UTF8))
                    {
                        foreach (var record in parser.Records)
                        {
                            record.Dump(fileWriter);
                        }
                    }

                    var descriptionPath = Path.Combine(file.DirectoryName, Path.GetFileNameWithoutExtension(file.Name) + ".txt");
                    Assert.True(File.Exists(descriptionPath), $"Description file '{descriptionPath}' does not exist.");
                }
                catch (Exception ex)
                {
                    failedFiles.AppendLine($"Error processing file '{file.FullName}': {ex.Message}");
                }
            }
            if (failedFiles.Length > 0)
            {
                throw new Exception($"The following files failed to process:\n{failedFiles}");
            }
        }

        [Theory]
        [InlineData("DateTimeColumns.opju")]
        public void DumpOneTestFilesWithOriginOpjuRecordParser(string partialName)
        {
            var path = AppDomain.CurrentDomain.BaseDirectory;

            // Search each of the parent directories to find the directory containing a csproj file, which is assumed to be the root of the project.
            while (path != null && !Directory.GetFiles(path, "*.csproj").Any())
            {
                path = Directory.GetParent(path)?.FullName;
            }

            var fileName = Path.Combine(path, "Serialization", "Origin", "TestFiles", "4.3683", partialName);

            var file = new FileInfo(fileName);


            var parser = new OriginOpjuRecordParser();
            var data = File.ReadAllBytes(file.FullName);
            parser.ParseIntoRecords(data);

            var dumpPath = Path.Combine(file.DirectoryName, Path.GetFileNameWithoutExtension(file.Name) + ".dump");

            using var fileWriter = new StreamWriter(dumpPath, false, Encoding.UTF8);

            foreach (var record in parser.Records)
            {
                record.Dump(fileWriter);
            }
        }
    }
}
