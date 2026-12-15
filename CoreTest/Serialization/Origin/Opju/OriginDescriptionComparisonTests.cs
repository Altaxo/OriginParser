using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Sdk;

namespace Altaxo.Serialization.Origin.Opju
{
  public class OriginDescriptionComparisonTests
  {
    private const string Description = """
      {
        "windows": [
          {
            "name": "Book1", "longName": "Book long", "folder": "/Project/Folder/Nested/",
            "created": "07.12.2026 17:30:59", "modified": "07.12.2026 17:31:00", "type": "workbook",
            "sheets": [
              { "name": "Sheet1", "columnCount": 2, "columns": [
                { "shortName": "A", "longName": "Values", "units": "m", "comments": "Comment", "formula": "x+1", "designation": "X", "firstRows": [1, null, "text"] },
                { "shortName": "B", "longName": "", "units": "", "comments": "", "formula": "", "designation": "Y", "firstRows": [-3743.761] }
              ] },
              { "name": "Sheet2", "columnCount": 1, "columns": [
                { "shortName": "A", "longName": "", "units": "", "comments": "", "formula": "", "designation": "None", "firstRows": [] }
              ] }
            ]
          },
          { "name": "Graph1", "longName": "Graph long", "folder": "/Project/", "created": "07.12.2026 17:30:59", "modified": "07.12.2026 17:31:00", "type": "graph" },
          { "name": "Matrix1", "longName": "", "folder": "/Project/Folder/", "created": "07.12.2026 17:30:59", "modified": "07.12.2026 17:31:00", "type": "matrixBook" },
          { "name": "Note1", "longName": "", "folder": null, "created": "07.12.2026 17:30:59", "modified": "07.12.2026 17:31:00", "type": "notes" }
        ]
      }
      """;

    private static OriginOpjuParser CreateParser()
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "CreationDate", "OneBookOneSheetTwoColumns.opju");
      using var stream = File.OpenRead(path);
      var parser = new OriginOpjuParser(stream);
      var book = Assert.Single(parser.Books);
      SetWindow(book, "Book1", "Book long", "Folder\\Nested");
      var first = new OriginOpjuParser.SpreadColumn("A")
      {
        LongName = "Values", Unit = "m", Comment = "Comment", Command = "x+1", ColumnType = SpreadColumnType.X,
        Data = [new Variant(1.0), default, new Variant("text"), new Variant(99.0)]
      };
      var second = new OriginOpjuParser.SpreadColumn("B")
      {
        ColumnType = SpreadColumnType.Y, DeserializedDataType = DeserializedDataType.Single,
        Data = [new Variant((double)-3743.761f)]
      };
      var empty = new OriginOpjuParser.SpreadColumn("A") { ColumnType = SpreadColumnType.Ignore, Data = [] };
      book.Sheets = [
        new OriginOpjuParser.Sheet(1, 4, [first, second]) { Name = "Sheet1" },
        new OriginOpjuParser.Sheet(2, 0, [empty]) { Name = "Sheet2" }
      ];
      var graph = new OriginOpjuParser.Graph();
      SetWindow(graph, "Graph1", "Graph long", "");
      parser.Graphs.Add(graph);
      var matrix = new OriginOpjuParser.Matrix();
      SetWindow(matrix, "Matrix1", "", "Folder");
      parser.Matrices.Add(matrix);
      var note = new OriginOpjuParser.Note();
      SetWindow(note, "Note1", "", null);
      parser.Notes.Add(note);
      return parser;
    }

    private static void SetWindow(OriginOpjuParser.Window window, string name, string longName, string? folder)
    {
      window.Name = name;
      window.LongName = longName;
      window.FolderName = folder!;
      window.CreationDate = new DateTimeOffset(2026, 12, 7, 17, 30, 59, TimeSpan.Zero).AddTicks(-100);
      window.ModificationDate = new DateTimeOffset(2026, 12, 7, 17, 31, 0, TimeSpan.Zero).AddTicks(100);
    }

    private static void Compare(string json, OriginOpjuParser parser)
    {
      using var document = JsonDocument.Parse(json);
      AdditionalUntrackedFilesTest.CompareDescription(document.RootElement, parser, "sample.json");
    }

    [Fact]
    public void ComparesAllWindowsAndWorkbookPreviews()
    {
      Compare(Description, CreateParser());
    }

    [Theory]
    [InlineData("\"displayed value\"")]
    [InlineData("\"\"")]
    [InlineData("123.5")]
    [InlineData("null")]
    public void SkipsUnresolvedCellReferenceForPreview(string expectedJson)
    {
      var parser = CreateParser();
      parser.Books[0].Sheets[0].Columns[0].Data[2] = new Variant("cell://Notes.Description");
      var root = JsonNode.Parse(Description)!;
      root["windows"]![0]!["sheets"]![0]!["columns"]![0]!["firstRows"]![2] = JsonNode.Parse(expectedJson);
      Compare(root.ToJsonString(), parser);

      root["windows"]![0]!["sheets"]![0]!["columns"]![1]!["firstRows"]![0] = 123;
      var error = Assert.ThrowsAny<XunitException>(() => Compare(root.ToJsonString(), parser));
      Assert.Contains("sheet 1, column 2, row 1", error.Message);
    }

    [Theory]
    [InlineData("CELL://Notes.Description")]
    [InlineData("prefix cell://Notes.Description")]
    [InlineData("ordinary text")]
    public void StillComparesOtherText(string actual)
    {
      var parser = CreateParser();
      parser.Books[0].Sheets[0].Columns[0].Data[2] = new Variant(actual);
      var error = Assert.ThrowsAny<XunitException>(() => Compare(Description, parser));
      Assert.Contains("sheet 1, column 1, row 3", error.Message);
    }

    [Theory]
    [InlineData("window", "window 'Missing'")]
    [InlineData("extra", "absent from description")]
    [InlineData("duplicate", "duplicate window")]
    [InlineData("type", "description type")]
    [InlineData("longName", "long name")]
    [InlineData("folder", "folder")]
    [InlineData("created", "creation date")]
    [InlineData("modified", "modification date")]
    [InlineData("sheetCount", "sheet count")]
    [InlineData("sheetName", "sheet 1, name")]
    [InlineData("columnCount", "column count")]
    [InlineData("columnName", "short name")]
    [InlineData("columnLongName", "long name")]
    [InlineData("units", "units")]
    [InlineData("comments", "comments")]
    [InlineData("designation", "designation")]
    [InlineData("formula", "formula")]
    [InlineData("number", "row 1")]
    [InlineData("blank", "row 2")]
    [InlineData("text", "row 3")]
    [InlineData("omittedValue", "row 3")]
    public void ReportsDifferences(string change, string expectedMessage)
    {
      var parser = CreateParser();
      var root = JsonNode.Parse(Description)!;
      var windows = root["windows"]!.AsArray();
      var book = windows[0]!;
      var sheets = book["sheets"]!.AsArray();
      var sheet = sheets[0]!;
      var columns = sheet["columns"]!.AsArray();
      var column = columns[0]!;
      switch (change)
      {
        case "window": book["name"] = "Missing"; break;
        case "extra": windows.RemoveAt(3); break;
        case "duplicate": windows.Add(windows[0]!.DeepClone()); break;
        case "type": book["type"] = "graph"; break;
        case "longName": windows[1]!["longName"] = "Wrong"; break;
        case "folder": book["folder"] = "/Project/Other/"; break;
        case "created": book["created"] = "07.12.2026 17:31:00"; break;
        case "modified": book["modified"] = "07.12.2026 17:30:59"; break;
        case "sheetCount": sheets.RemoveAt(1); break;
        case "sheetName": sheet["name"] = "Wrong"; break;
        case "columnCount": columns.RemoveAt(1); sheet["columnCount"] = 1; break;
        case "columnName": column["shortName"] = "Wrong"; break;
        case "columnLongName": column["longName"] = "Wrong"; break;
        case "units": column["units"] = "Wrong"; break;
        case "comments": column["comments"] = "Wrong"; break;
        case "designation": column["designation"] = "Y"; break;
        case "formula": column["formula"] = "Wrong"; break;
        case "number": column["firstRows"]![0] = 2; break;
        case "blank": column["firstRows"]![1] = "not blank"; break;
        case "text": column["firstRows"]![2] = "wrong"; break;
        case "omittedValue": column["firstRows"]!.AsArray().RemoveAt(2); break;
        default: throw new InvalidOperationException(change);
      }
      var error = Assert.ThrowsAny<XunitException>(() => Compare(root.ToJsonString(), parser));
      Assert.Contains("sample.json", error.Message);
      Assert.Contains(expectedMessage, error.Message);
    }

    [Theory]
    [InlineData("0,3*(0,75)*1,95*10^(-2)*exp(-[3000/(8,314*Col(F))])*Col(A)", "0.3*(0.75)*1.95*10^(-2)*exp(-[3000/(8.314*Col(F))])*Col(A)", true)]
    [InlineData("1.25+2,5e-3", "1,25+2.5e-3", true)]
    [InlineData("1,25+2", "1.26+2", false)]
    [InlineData("1,25+2", "1.25-2", false)]
    [InlineData("f(1, 2)", "f(1. 2)", false)]
    [InlineData("\"1,25\"+2,5", "\"1.25\"+2.5", false)]
    [InlineData("'1,25'+2,5", "'1.25'+2.5", false)]
    [InlineData("\"a\\\"1,25\"+2,5", "\"a\\\"1.25\"+2.5", false)]
    public void ComparesFormulaDecimalSeparators(string expected, string actual, bool equal)
    {
      var parser = CreateParser();
      parser.Notes.Clear();
      parser.Books[0].Sheets[0].Columns[0].Command = actual;
      var root = JsonNode.Parse(Description)!;
      var windows = root["windows"]!.AsArray();
      while (windows.Count > 1)
        windows.RemoveAt(windows.Count - 1);
      windows[0]!["sheets"]![0]!["columns"]![0]!["formula"] = expected;

      if (equal)
        Compare(root.ToJsonString(), parser);
      else
      {
        var error = Assert.ThrowsAny<XunitException>(() => Compare(root.ToJsonString(), parser));
        Assert.Contains("sheet 1, column 1, formula", error.Message);
      }
    }

    [Fact]
    public void MissingDescriptionIsOptionalAndPresentDescriptionIsRead()
    {
      var directory = Path.Combine(Path.GetTempPath(), "origin-description-test-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(directory);
      var file = new FileInfo(Path.Combine(directory, "project.opju"));
      var jsonPath = Path.ChangeExtension(file.FullName, ".json");
      try
      {
        var parser = CreateParser();
        AdditionalUntrackedFilesTest.CompareWithDescription(file, parser);
        File.WriteAllText(jsonPath, Description);
        AdditionalUntrackedFilesTest.CompareWithDescription(file, parser);
        File.WriteAllText(jsonPath, "not json");
        Assert.ThrowsAny<JsonException>(() => AdditionalUntrackedFilesTest.CompareWithDescription(file, parser));
      }
      finally
      {
        if (File.Exists(jsonPath)) File.Delete(jsonPath);
        Directory.Delete(directory);
      }
    }
  }
}
