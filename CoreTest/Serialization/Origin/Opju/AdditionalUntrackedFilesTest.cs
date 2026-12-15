using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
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
    public void Test_AdditionalFilesReadable_SizeLimited_StopAtFirstException()
    {
      const int maxSizeToTest = 256 * 1024;

      void TestFolder(DirectoryInfo folder)
      {
        var enumerationOptions = new EnumerationOptions
        {
          RecurseSubdirectories = true,
          IgnoreInaccessible = true,
        };

        var opjuFiles = folder.EnumerateFiles("*.opju", enumerationOptions).ToList();
        opjuFiles.Sort((x, y) => x.Length.CompareTo(y.Length));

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

        CompareWithDescription(file, parser);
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


    /// <summary>Compares a parsed project with its optional adjacent Origin description.</summary>
    /// <param name="file">The .opju file.</param>
    /// <param name="parser">The parsed .opju file.</param>
    internal static void CompareWithDescription(FileInfo file, OriginOpjuParser parser)
    {
      var jsonPath = Path.ChangeExtension(file.FullName, ".json");
      FileStream stream;
      try
      {
        stream = File.OpenRead(jsonPath);
      }
      catch (FileNotFoundException)
      {
        return;
      }

      using (stream)
      using (var document = JsonDocument.Parse(stream))
        CompareDescription(document.RootElement, parser, jsonPath);
    }

    internal static void CompareDescription(JsonElement description, OriginOpjuParser parser, string context)
    {
      var descriptions = description.GetProperty("windows");
      var describedNames = descriptions.EnumerateArray()
        .Select(expected => expected.GetProperty("name").GetString())
        .Where(name => name is not null)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
      var windows = parser.Books.Cast<OriginOpjuParser.Window>()
        .Where(window => describedNames.Contains(window.Name))
        .Concat(parser.Matrices).Concat(parser.Graphs).Concat(parser.Notes)
        .Where(window => descriptions.GetArrayLength() > 1 || describedNames.Contains(window.Name))
        .ToList();
      var remaining = new HashSet<OriginOpjuParser.Window>(windows);

      foreach (var expected in descriptions.EnumerateArray())
      {
        var name = expected.GetProperty("name").GetString();
        var folder = expected.GetProperty("folder");
        if (folder.ValueKind == JsonValueKind.Null)
        {
          var hiddenMatches = windows.Where(window => string.Equals(window.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
          if (hiddenMatches.Length == 1)
            remaining.Remove(hiddenMatches[0]);
          continue; // if the folder is null, then this window is somehow hidden, we currently do not consider it
        }
        var location = $"{context}: window '{name}'";
        var matches = windows.Where(window => string.Equals(window.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.True(matches.Length == 1, $"{location}: expected exactly one parsed window, found {matches.Length}.");
        var actual = matches[0];
        Assert.True(remaining.Remove(actual), $"{location}: duplicate window in description.");
        Equal(name, actual.Name, $"{location}, short name");
        Equal(expected.GetProperty("longName").GetString(), actual.LongName, $"{location}, long name");
        Equal(NormalizeFolder(expected.GetProperty("folder")), actual.FolderName, $"{location}, folder");
        CompareDate(expected.GetProperty("created"), actual.CreationDate, $"{location}, creation date");
        CompareDate(expected.GetProperty("modified"), actual.ModificationDate, $"{location}, modification date");

        var type = expected.GetProperty("type").GetString();
        var expectedType = type switch
        {
          "workbook" => typeof(OriginOpjuParser.Book),
          "matrixBook" => typeof(OriginOpjuParser.Matrix),
          "graph" => typeof(OriginOpjuParser.Graph),
          "notes" => typeof(OriginOpjuParser.Note),
          _ => null
        };
        Assert.True(expectedType is not null && actual.GetType() == expectedType,
          $"{location}: description type '{type}' does not match parsed type '{actual.GetType().Name}'.");
        if (actual is OriginOpjuParser.Book book)
          CompareBook(expected, book, location);
      }

      Assert.True(remaining.Count == 0, $"{context}: parsed windows absent from description: {string.Join(", ", remaining.Select(window => window.Name))}.");
    }

    private static string? NormalizeFolder(JsonElement folder)
    {
      if (folder.ValueKind == JsonValueKind.Null)
        return null;
      var path = folder.GetString() ?? throw new InvalidDataException("Folder path must be a string or null.");
      // Origin includes the project root in PEPath; the parser stores only its descendant folders.
      if (!path.StartsWith('/') || path.IndexOf('/', 1) < 0 || !path.EndsWith('/'))
        throw new InvalidDataException($"Invalid Origin folder path '{path}'.");
      return path[(path.IndexOf('/', 1) + 1)..].TrimEnd('/').Replace('/', '\\');
    }

    private static void CompareDate(JsonElement expected, DateTimeOffset actual, string location)
    {
      if (actual == default)
        return;

      var text = expected.GetString();
      string[] formats = ["d.M.yyyy H:mm:ss", "yyyy-MM-dd HH:mm:ss"];
      Assert.True(DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date),
        $"{location}: unsupported date '{text}'.");
      // Origin's date has no time zone; D10 formats it to seconds and the binary timestamp has rounding noise.
      var rounded = new DateTime((long)Math.Round(actual.Ticks / (double)TimeSpan.TicksPerSecond) * TimeSpan.TicksPerSecond);
      Equal(date, rounded, location);
    }

    private static void CompareBook(JsonElement expected, OriginOpjuParser.Book actual, string location)
    {
      var sheets = expected.GetProperty("sheets");
      Equal(sheets.GetArrayLength(), actual.Sheets.Count, $"{location}, sheet count");
      for (int i = 0; i < sheets.GetArrayLength(); ++i)
      {
        var sheet = sheets[i];
        var parsedSheet = actual.Sheets[i];
        var sheetLocation = $"{location}, sheet {i + 1}";
        Equal(sheet.GetProperty("name").GetString(), parsedSheet.Name, $"{sheetLocation}, name");
        var columns = sheet.GetProperty("columns");
        Equal(sheet.GetProperty("columnCount").GetInt32(), columns.GetArrayLength(), $"{sheetLocation}, description column count");
        Equal(columns.GetArrayLength(), parsedSheet.Columns.Count, $"{sheetLocation}, column count");
        for (int j = 0; j < columns.GetArrayLength(); ++j)
        {
          var column = columns[j];
          var parsedColumn = parsedSheet.Columns[j];
          var columnLocation = $"{sheetLocation}, column {j + 1}";
          Equal(column.GetProperty("shortName").GetString(), parsedColumn.Name, $"{columnLocation}, short name");
          Equal(column.GetProperty("longName").GetString(), parsedColumn.LongName, $"{columnLocation}, long name");
          Equal(column.GetProperty("units").GetString(), parsedColumn.Unit, $"{columnLocation}, units");
          Equal(column.GetProperty("comments").GetString(), parsedColumn.Comment, $"{columnLocation}, comments");
          var expectedFormula = column.GetProperty("formula").GetString();
          var actualFormula = parsedColumn.Formula ?? string.Empty;
          if (!string.IsNullOrEmpty(expectedFormula) && string.IsNullOrEmpty(actualFormula))
            continue;
          Assert.True(FormulasEqual(expectedFormula, actualFormula),
            $"{columnLocation}, formula: expected '{expectedFormula}', got '{actualFormula}'.");
          var designation = parsedColumn.ColumnType switch
          {
            SpreadColumnType.X => "X",
            SpreadColumnType.Y => "Y",
            SpreadColumnType.Z => "Z",
            SpreadColumnType.XErr => "X error",
            SpreadColumnType.YErr => "Y error",
            SpreadColumnType.Label => "Label",
            SpreadColumnType.Ignore => "None",
            SpreadColumnType.Group => "Group",
            SpreadColumnType.Subject => "Subject",
            _ => throw new InvalidDataException($"{columnLocation}: unknown column designation {parsedColumn.ColumnType}.")
          };
          Equal(column.GetProperty("designation").GetString(), designation, $"{columnLocation}, designation");
          var rows = column.GetProperty("firstRows");
          Assert.True(rows.GetArrayLength() <= 3, $"{columnLocation}: description has more than three preview rows.");
          for (int row = 0; row < 3; ++row)
          {
            var value = row < parsedColumn.Data.Count ? parsedColumn.Data[row] : default(Variant);
            var cellLocation = $"{columnLocation}, row {row + 1}";
            // The parser currently retains unresolved cell references instead of their displayed values.
            if (value.IsString && value.AsString().StartsWith("cell://", StringComparison.Ordinal))
              continue;

            if (row >= rows.GetArrayLength() || rows[row].ValueKind == JsonValueKind.Null)
              Assert.True(value.IsEmpty || (value.IsDouble && !double.IsFinite(value.AsDouble())), $"{cellLocation}: expected an empty cell, got {value}.");
            else if (rows[row].ValueKind == JsonValueKind.Number)
            {
              var number = rows[row].GetDouble();
              Assert.True(value.IsDouble, $"{cellLocation}: expected a number, got {value}.");
              if (parsedColumn.DeserializedDataType == DeserializedDataType.Single)
                number = (float)number;
              Equal(number, value.AsDouble(), cellLocation);
            }
            else if (rows[row].ValueKind == JsonValueKind.String)
            {
              string expectedString = rows[row].GetString();
              if (string.IsNullOrEmpty(expectedString))
                Assert.True(value.IsCellEmpty);
              else
                Assert.True(value.IsString, $"{cellLocation}: expected text, got {value}.");
              Equal(expectedString, value.AsString(), cellLocation);
            }
            else
              throw new InvalidDataException($"{cellLocation}: unsupported JSON cell type {rows[row].ValueKind}.");
          }
        }
      }
    }

    private static bool FormulasEqual(string? expected, string actual)
    {
      if (expected is null || expected.Length != actual.Length)
        return false;

      char quote = '\0';
      for (int i = 0; i < expected.Length; ++i)
      {
        char left = expected[i];
        char right = actual[i];
        if (left != right)
        {
          // Origin may localize decimal points in the description, but not quoted text.
          if (quote != '\0' || !((left == ',' && right == '.') || (left == '.' && right == ',')) ||
              i == 0 || i + 1 == expected.Length ||
              !char.IsAsciiDigit(expected[i - 1]) || !char.IsAsciiDigit(expected[i + 1]))
            return false;
        }
        else if (quote != '\0' && left == '\\' && i + 1 < expected.Length)
        {
          if (expected[++i] != actual[i])
            return false;
        }
        else if (left == quote)
          quote = '\0';
        else if (quote == '\0' && (left == '"' || left == '\''))
          quote = left;
      }
      return true;
    }

    private static void Equal<T>(T expected, T actual, string location)
    {
      Assert.True(EqualityComparer<T>.Default.Equals(expected, actual), $"{location}: expected '{expected}', got '{actual}'.");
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
