using System;
using System.IO;
using System.Text;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  /// <summary>
  /// Tests if .opju files in additional folders (not included in the test folder) are readable.
  /// This test expect that there is a file 'AdditionalFoldersWithOpjuFiles.txt' in the test file folder,
  /// which you have to create (this file is not tracked in Git).
  /// This text file should contain additional folder names (each folder name located on a separate line) which contains .opju files.
  /// The folders are searched then recursively for .opju files to test.
  /// The test will not fail if there is no such 'AdditionalFoldersWithOpjuFiles.txt' file,
  /// or if the additional folders do not contain .opju files.
  /// </summary>
  public class AdditionalUntrackedFilesTest
  {
    /// <summary>Gets the directory containing the legacy OPJ test fixtures.</summary>
    public string TestFilePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"Serialization\Origin\TestFiles");


    /// <summary>
    /// Tests if .opju files in additional folders (not included in the test folder) are readable.
    /// This test expect that there is a file 'AdditionalFoldersWithOpjFiles.txt' in the test file folder,
    /// which you have to create (this file is not tracked in Git).
    /// This text file should contain additional folder names (each folder name located on a separate line) which contains .opju files.
    /// The folders are searched then recursively for .opju files to test.
    /// The test will not fail if there is no such 'AdditionalFoldersWithOpjuFiles.txt' file,
    /// or if the additional folders do not contain .opju files.
    /// </summary>
    [Fact]
    public void Test_AdditionalFilesReadable_Below10M_StopAtFirstException()
    {
      const int maxSizeToTest = 100 * 1000;

      void TestFolder(DirectoryInfo folder)
      {
        var enumerationOptions = new EnumerationOptions
        {
          RecurseSubdirectories = true,
          IgnoreInaccessible = true,
        };

        var opjuFiles = folder.EnumerateFiles("*.opju", enumerationOptions);

        foreach (var file in opjuFiles)
        {
          if (file.Length > maxSizeToTest)
          {
            continue;
          }
          TestFile(file);
        }
      }

      void TestFile(FileInfo file)
      {
        using var str = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
        var (isOpju, versionString) = OriginOpjuParser.CheckFile(str);
        var parser = new OriginOpjuParser();
        try
        {
          parser.ParseIntoRecords(str);
        }
        catch (Exception ex)
        {
          throw new Exception($"Error reading file {file.FullName}: {ex.Message}", ex);
        }
        finally
        {
          var bytes = File.ReadAllBytes(file.FullName);
          parser.FillUpWithUnknownRegionRecords(bytes);
          var dumpPath = Path.Combine(file.DirectoryName, Path.GetFileNameWithoutExtension(file.Name) + ".dump");
          using (var fileWriter = new StreamWriter(dumpPath, false, Encoding.UTF8))
          {
            foreach (var record in parser.Records)
            {
              record.Dump(fileWriter);
            }
          }
        }
      }

      var additionalFoldersFile = new FileInfo(Path.Combine(TestFilePath, "AdditionalFoldersWithOpjuFiles.txt"));

      if (additionalFoldersFile.Exists) // Note that it is not an error if there is no such file
      {
        using var fr = new StreamReader(additionalFoldersFile.FullName, true);
        string? line;
        while (null != (line = fr.ReadLine()))
        {
          line = line.Trim();
          if (!string.IsNullOrEmpty(line) && line[0] != '#')
          {
            var file = new FileInfo(line.Trim().Trim('"'));
            if (file.Exists)
            {
              TestFile(file);
              continue;
            }
            var folder = new DirectoryInfo(line);
            if (folder.Exists)
            {
              TestFolder(folder);
              continue;
            }
          }
        }
      }

    }

#if false
    /// <summary>
    /// Tests if .opju files in additional folders (not included in the test folder) are readable.
    /// This test expect that there is a file 'AdditionalFoldersWithOpjFiles.txt' in the test file folder,
    /// which you have to create (this file is not tracked in Git).
    /// This text file should contain additional folder names (each folder name located on a separate line) which contains .opju files.
    /// The folders are searched then recursively for .opju files to test.
    /// The test will not fail if there is no such 'AdditionalFoldersWithOpjuFiles.txt' file,
    /// or if the additional folders do not contain .opju files.
    /// </summary>
    [Fact]
    public void Test_AdditionalFilesReadable()
    {
      var listOfPassedFiles = new List<FileInfo>();
      var listOfFailedFiles = new List<(FileInfo fileInfo, Exception exception)>();
      var listOfCorruptedFiles = new List<(FileInfo fileInfo, Exception exception)>();

      void TestFolder(DirectoryInfo folder)
      {
        var enumerationOptions = new EnumerationOptions
        {
          RecurseSubdirectories = true,
          IgnoreInaccessible = true,
        };

        var opjuFiles = folder.EnumerateFiles("*.opju", enumerationOptions);

        foreach (var file in opjuFiles)
        {
          TestFile(file);
        }
      }

      void TestFile(FileInfo file)
      {
        using var str = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
        var (isOpju, versionString) = OriginOpjuParser.CheckFile(str);
        if (!isOpju)
        {
          listOfCorruptedFiles.Add((file, new Exception($"Not a valid OPJU file: {versionString}")));
          return;
        }
        try
        {
          var reader = new OriginOpjuParser(str);
          listOfPassedFiles.Add(file);
        }
        catch (EndOfStreamException ex)
        {
          listOfCorruptedFiles.Add((file, ex));
        }
        catch (Exception ex)
        {
          listOfFailedFiles.Add((file, ex));
        }
      }

      var additionalFoldersFile = new FileInfo(Path.Combine(TestFilePath, "AdditionalFoldersWithOpjuFiles.txt"));

      if (additionalFoldersFile.Exists) // Note that it is not an error if there is no such file
      {
        using var fr = new StreamReader(additionalFoldersFile.FullName, true);
        string? line;
        while (null != (line = fr.ReadLine()))
        {
          line = line.Trim();
          if (!string.IsNullOrEmpty(line) && line[0] != '#')
          {
            var file = new FileInfo(line.Trim().Trim('"'));
            if (file.Exists)
            {
              TestFile(file);
              continue;
            }
            var folder = new DirectoryInfo(line);
            if (folder.Exists)
            {
              TestFolder(folder);
              continue;
            }
          }
        }
      }
      if (listOfFailedFiles.Count > 0 || listOfCorruptedFiles.Count > 0)
      {
        // Set a break point here to inspect the list of failed files
      }

      if (listOfCorruptedFiles.Count > 0 || listOfFailedFiles.Count > 0)
      {
        var stb = new StringBuilder();
        if (listOfCorruptedFiles.Count > 0)
        {
          stb.AppendLine("List of corrupted files:");
          foreach (var file in listOfCorruptedFiles)
          {
            stb.AppendLine($"\"{file.fileInfo.FullName}\"\t{file.exception.Message}");
          }
        }

        if (listOfFailedFiles.Count > 0)
        {

          stb.AppendLine($"List of failed files ({listOfFailedFiles.Count} failed / {listOfPassedFiles.Count} passed) :");
          foreach (var file in listOfFailedFiles)
          {
            stb.AppendLine($"\"{file.fileInfo.FullName}\"\t{file.exception.Message}");
          }
        }
        Assert.Fail(stb.ToString());
      }

    }
#endif
  }
}
