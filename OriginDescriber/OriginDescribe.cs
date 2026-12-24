// Describe Origin projects as JSON using the Origin COM automation server.
// Usage from the OriginDescriber directory: dotnet run -- <folder> [--refresh] [--recursively] [--fulldata]
// --recursively also searches subfolders; inaccessible folders are ignored.
// Requires the .NET 11 SDK, Windows, and a licensed Origin installation.
// If Origin is installed elsewhere, set ORIGIN_INTEROP_DLL to its matching
// Interop.Origin.dll before running. Projects are opened read-only. Existing JSON
// files are skipped unless --refresh is supplied; column previews contain up to
// three rows unless --fulldata is given, which outputs all rows. Loose datasets
// are listed separately, not as workbook windows. Column format metadata includes
// Origin's raw format codes; unresolved display names are null and custom display
// strings are reported separately. Column index is zero-based, width is in
// character units, and rows is the column's data row count. Refresh existing JSON
// to include new metadata. A .opj and .opju with the same base name cannot share a .json.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Origin;

namespace OriginDescriber;

internal static class OriginDescribe
{
    // These Origin C functions expose information not available through COM.
    private const string HelperSource = @"
#include <Origin.h>
string od_dates(string name)
{
    PageBase page = Project.Pages(name);
    PageSystemInfo info;
    string result;
    if(page && page.GetPageSystemInfo(&info))
        result.Format(""%.10f|%.10f"", info.dCreated, info.dModified);
    return result;
}
string od_plot_range(string name, int layer, int plot)
{
    GraphPage page = Project.GraphPages(name);
    if(!page) return """";
    GraphLayer gl = page.Layers(layer);
    if(!gl) return """";
    DataPlot dp = gl.DataPlots(plot);
    if(!dp) return """";
    string range;
    if(!dp.GetRangeString(range, NTYPE_BOOKSHEET_XY_RANGE | NTYPE_ADD_ROW_RANGE))
        return """";
    return range;
}
string od_layout_names()
{
    string result;
    foreach(LayoutPage page in Project.LayoutPages)
        result += page.GetName() + ""|"";
    return result;
}
string od_loose_dataset_names()
{
    string result;
    foreach(string name in Project.LooseDatasetNames)
        result += name + ""|"";
    return result;
}
string od_layout_objects(string name)
{
    Layout layout(name);
    if(!layout) return """";
    string result;
    foreach(GraphObject obj in layout.GraphObjects)
        result += obj.GetName() + ""|"";
    return result;
}
string od_layout_object_info(string name, string object_name)
{
    Layout layout(name);
    if(!layout) return """";
    GraphObject obj = layout.GraphObjects(object_name);
    if(!obj) return """";
    string type = obj.GetObjectType();
    if(type == ""Text"") return type + ""|"" + obj.Text;
    return type + ""|"";
}
";

    private static IOApplication app;
    private static readonly string[] Designations = {
        "Y", "None", "Y error", "X", "Label", "Z", "X error", "Group", "Subject"
    };
    // Origin's built-in time subformats are indexed in display order.
    private static readonly string[] TimeDisplayFormats = {
        "HH:mm", "HH", "HH:mm:ss", "HH:mm:ss.##", "hh pm", "hh:mm pm",
        "mm:ss", "mm:ss.##", "HHmm", "HHmmss", "HH:mm:ss.###", "DDD",
        "DDD:HH", "DDD:HH:mm", "DDD:HH:mm:ss", "DDD:HH:mm:ss.##", "DDD:HH:mm:ss.######"
    };

    internal static int Run(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: dotnet run -- <folder> [--refresh] [--recursively] [--fulldata]");
            return 2;
        }
        bool refresh = false;
        bool recursive = false;
        bool fullData = false;
        foreach (string arg in args.Skip(1))
        {
            if (arg == "--refresh") refresh = true;
            else if (arg == "--recursively") recursive = true;
            else if (arg == "--fulldata") fullData = true;
            else
            {
                Console.Error.WriteLine("Usage: dotnet run -- <folder> [--refresh] [--recursively] [--fulldata]");
                return 2;
            }
        }

        string helperDirectory = null;
        try
        {
            string folder = Path.GetFullPath(args[0]);
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
            var found = new List<string>();
            CollectProjects(folder, found, recursive);
            string[] projects = found.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
            var collisions = projects.GroupBy(p => Path.ChangeExtension(p, ".json"), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1).ToList();
            if (collisions.Count != 0)
                throw new InvalidOperationException("Projects have conflicting JSON names: " +
                    String.Join("; ", collisions.Select(g => String.Join(", ", g.ToArray())).ToArray()));
            Console.WriteLine("{0} project files found", projects.Length);
            var pending = projects.Where(p => refresh || !File.Exists(Path.ChangeExtension(p, ".json"))).ToArray();
            if (pending.Length == 0) return 0;

            helperDirectory = Path.Combine(Path.GetTempPath(), "origin-describe-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(helperDirectory);
            string helper = Path.Combine(helperDirectory, "origin_describe_helpers.c");
            File.WriteAllText(helper, HelperSource, Encoding.ASCII);
            app = new Origin.Application();
            app.Visible = MAINWND_VISIBLE.MAINWND_SHOW;
            Execute("sec -poc;");
            app.LTStr["__od_helper"] = helper;
            Execute("__od_load = run.LoadOC(%(__od_helper$), 16);");
            double loadResult = app.Evaluate("__od_load");
            if (loadResult != 0) throw new InvalidOperationException("Origin C helper compilation failed: " + loadResult);

            int failures = 0;
            for (int i = 0; i < pending.Length; i++)
            {
                string project = pending[i];
                Console.WriteLine("[{0}/{1}] {2}", i + 1, pending.Length, project);
                try
                {
                    if (!app.Load(project, true)) throw new InvalidOperationException("Origin could not open the project");
                    var description = Describe(project, fullData);
                    string json = JsonSerializer.Serialize(description, new JsonSerializerOptions { MaxDepth = 200, WriteIndented = true });
                    WriteOutput(Path.ChangeExtension(project, ".json"), json, refresh);
                }
                catch (Exception ex)
                {
                    failures++;
                    Console.Error.WriteLine("Failed: {0}\n{1}", project, ex);
                }
            }
            Console.WriteLine("Finished: {0} succeeded, {1} failed, {2} skipped.",
                pending.Length - failures, failures, projects.Length - pending.Length);
            return failures == 0 ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            if (app != null)
            {
                try { app.Exit(); }
                catch (Exception ex) { Console.Error.WriteLine("Could not close the Origin instance: " + ex.Message); }
            }
            if (helperDirectory != null)
            {
                try
                {
                    string helper = Path.Combine(helperDirectory, "origin_describe_helpers.c");
                    if (File.Exists(helper)) File.Delete(helper);
                    Directory.Delete(helperDirectory);
                }
                catch (IOException ex) { Console.Error.WriteLine("Could not remove temporary helper: " + ex.Message); }
                catch (UnauthorizedAccessException ex) { Console.Error.WriteLine("Could not remove temporary helper: " + ex.Message); }
            }
        }
    }

    // Collects .opj/.opju files from a folder; with recursive=true also from
    // subfolders. Folders that cannot be accessed are silently skipped.
    private static void CollectProjects(string folder, List<string> projects, bool recursive)
    {
        try
        {
            foreach (string file in Directory.GetFiles(folder))
            {
                string extension = Path.GetExtension(file);
                if (String.Equals(extension, ".opju", StringComparison.OrdinalIgnoreCase)
                    || String.Equals(extension, ".opj", StringComparison.OrdinalIgnoreCase))
                    projects.Add(file);
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        if (!recursive) return;
        string[] subfolders;
        try { subfolders = Directory.GetDirectories(folder); }
        catch (UnauthorizedAccessException) { return; }
        catch (IOException) { return; }
        foreach (string subfolder in subfolders) CollectProjects(subfolder, projects, recursive);
    }

    private static void Execute(string script)
    {
        if (!app.Execute(script, Type.Missing))
            throw new InvalidOperationException("Origin failed to execute LabTalk: " + script);
    }

    private static string LabTalkString(string expression)
    {
        Execute("__od_result$ = " + expression + ";");
        return app.LTStr["__od_result"] ?? "";
    }

    private static string[] Names(string expression)
    {
        return LabTalkString(expression).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
    }

    private static object Number(double value)
    {
        return Double.IsNaN(value) || Double.IsInfinity(value) ? null : (object)value;
    }

    private static IDictionary<string, object> Describe(string project, bool fullData)
    {
        var result = new Dictionary<string, object>();
        result["project"] = Path.GetFileName(project);
        var folders = new List<string>();
        AddFolders(app.RootFolder, folders);
        result["folders"] = folders;
        var layouts = new HashSet<string>(Names("od_layout_names()$"), StringComparer.OrdinalIgnoreCase);
        var windows = new List<object>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PageBase page in app.PageBases)
        {
            windows.Add(DescribePage(page, layouts, fullData));
            seen.Add(page.Name);
        }
        foreach (Note note in app.Notes)
        {
            if (seen.Add(note.Name)) windows.Add(DescribePage((PageBase)note, layouts, fullData));
        }
        result["windows"] = windows;
        result["looseDatasets"] = Names("od_loose_dataset_names()$");
        return result;
    }

    private static void AddFolders(Folder folder, List<string> result)
    {
        result.Add(folder.Path);
        foreach (Folder child in folder.Folders) AddFolders(child, result);
    }

    private static IDictionary<string, object> DescribePage(PageBase page, HashSet<string> layouts, bool fullData)
    {
        string name = page.Name;
        string[] dates = LabTalkString("od_dates(\"" + name + "\")$").Split('|');
        if (dates.Length != 2 || dates.Any(String.IsNullOrEmpty))
            throw new InvalidOperationException("Could not get Origin window dates for " + name);
        string created = LabTalkString("\"$(" + dates[0] + ",D10)\"");
        string modified = LabTalkString("\"$(" + dates[1] + ",D10)\"");
        if (created.Length == 0 || modified.Length == 0)
            throw new InvalidOperationException("Could not format Origin window dates for " + name);
        var result = new Dictionary<string, object>();
        result["name"] = name;
        result["longName"] = page.LongName;
        result["folder"] = page.PEPath;
        result["created"] = created;
        result["modified"] = modified;
        result["comment"] = page.Comments;
        result["typeCode"] = page.Type;
        if (layouts.Contains(name))
        {
            result["type"] = "layout";
            result["objects"] = LayoutObjects(name);
        }
        else if (page.Type == (int)PAGETYPES.OPT_WORKSHEET)
        {
            result["type"] = "workbook";
            result["sheets"] = WorksheetSheets((Page)page, fullData);
        }
        else if (page.Type == (int)PAGETYPES.OPT_MATRIX)
        {
            result["type"] = "matrixBook";
            result["sheets"] = MatrixSheets((Page)page);
        }
        else if (page.Type == (int)PAGETYPES.OPT_GRAPH)
        {
            result["type"] = "graph";
            result["layers"] = GraphLayers((Page)page);
        }
        else if (page.Type == (int)PAGETYPES.OPT_NOTES)
        {
            Note note = (Note)page;
            result["type"] = "notes";
            result["text"] = note.Text;
            result["syntaxCode"] = Number(note.GetNumProp("syntax"));
        }
        else if (page.Type == (int)PAGETYPES.OPT_IMAGE)
        {
            result["type"] = "image";
            result["width"] = Number(page.GetNumProp("Width"));
            result["height"] = Number(page.GetNumProp("Height"));
            result["channels"] = Number(page.GetNumProp("Channels"));
            result["frames"] = Number(page.GetNumProp("Frames"));
            result["mediaTypeCode"] = Number(page.GetNumProp("Media"));
        }
        else result["type"] = "other";
        return result;
    }

    private static void AddConnector(OriginObject sheet, IDictionary<string, object> result)
    {
        if (sheet.GetNumProp("HasDC") != 0)
        {
            var book = (OriginObject)sheet.Parent;
            result["dataConnector"] = new Dictionary<string, object> {
                { "type", book.GetStrProp("DC.Type") }, { "source", sheet.GetStrProp("DC.Source") }
            };
        }
    }

    private static List<object> WorksheetSheets(Page page, bool fullData)
    {
        var sheets = new List<object>();
        foreach (Layer layer in page.Layers)
        {
            Worksheet sheet = (Worksheet)layer;
            var entry = new Dictionary<string, object> {
                { "name", sheet.Name }, { "longName", sheet.LongName },
                { "comment", sheet.GetStrProp("comments") }, { "rows", Number(sheet.GetNumProp("maxrows")) }, { "columnCount", sheet.Cols }
            };
            AddConnector((OriginObject)sheet, entry);
            var columns = new List<object>();
            foreach (Column column in sheet.Columns)
            {
                int code = (int)column.Type;
                COLDATAFORMAT dataFormat = column.DataFormat;
                int displayFormat = column.DisplayFormat;
                // Preview mode reads rows 0-2; --fulldata reads every row of the column.
                int lastRow = fullData ? Math.Max(0, column.Rows - 1) : 2;
                Array data = column.GetData(ARRAYDATAFORMAT.ARRAY1D_VARIANT, 0, lastRow, 0) as Array;
                var preview = new List<object>();
                if (data != null)
                    foreach (object value in data) preview.Add(JsonValue(value));
                var columnEntry = new Dictionary<string, object> {
                    { "shortName", column.Name }, { "longName", column.LongName },
                    { "units", column.Units }, { "comments", column.Comments },
                    { "index", column.Index }, { "dataset", column.GetDatasetName() }, { "range", column.Range },
                    { "rows", column.Rows }, { "width", Number(column.GetNumProp("width")) }, { "visible", column.Show != 0 },
                    { "designation", code >= 0 && code < Designations.Length ? Designations[code] : "unknown (" + code + ")" },
                    { "designationCode", code },
                    { "format", ColumnFormat(dataFormat) }, { "dataFormatCode", (int)dataFormat },
                    { "numericDataType", NumericDataType(dataFormat) },
                    { "displayFormat", ColumnDisplayFormat(dataFormat, displayFormat) },
                    { "displayFormatCode", displayFormat }, { "customDisplay", column.CustomDisplay },
                    { "digitMode", column.DigitMode.ToString() }, { "digits", column.Digits },
                    { "evenSampling", column.EvenSampling },
                    { "formula", column.GetStrProp("formula") }, { "formulaRange", column.GetStrProp("formularange") },
                    { "formulaScript", column.GetStrProp("script") }, { "pythonFormula", column.GetStrProp("py") },
                    { "formulaRecalculateCode", Number(column.GetNumProp("svrm")) },
                    { "mirrorSource", column.GetStrProp("link") }, { "firstRows", preview }
                };
                if (dataFormat == COLDATAFORMAT.DF_TEXT)
                    columnEntry["textWidth"] = Number(column.GetNumProp("twidth"));
                double filterCode = column.GetNumProp("filter");
                if (filterCode != 0)
                    columnEntry["filter"] = new Dictionary<string, object> {
                        { "typeCode", Number(filterCode) }, { "enabled", column.GetNumProp("filterenabled") != 0 },
                        { "expression", column.GetStrProp("filter") }, { "variable", column.GetStrProp("filterx") },
                        { "preScript", column.GetStrProp("filterprescript") }
                    };
                bool isCategorical = column.GetNumProp("iscat") != 0;
                columnEntry["isCategorical"] = isCategorical;
                if (isCategorical)
                {
                    // COM returns the category map as a variant array.
                    object rawCategories = column.CategMapCategories;
                    if (rawCategories != null && !(rawCategories is Array))
                        throw new InvalidOperationException("Unexpected category map for " + column.Range);
                    List<object> categories = null;
                    if (rawCategories is Array categoryArray)
                    {
                        categories = new List<object>();
                        foreach (object value in categoryArray) categories.Add(JsonValue(value));
                    }
                    columnEntry["categorical"] = new Dictionary<string, object> {
                        { "type", column.CategMapType.ToString() }, { "typeCode", (int)column.CategMapType },
                        { "sortCode", column.CategMapSort }, { "categories", categories }
                    };
                }
                columns.Add(columnEntry);
            }
            entry["columns"] = columns;
            sheets.Add(entry);
        }
        return sheets;
    }

    private static string ColumnFormat(COLDATAFORMAT format)
    {
        switch (format)
        {
            case COLDATAFORMAT.DF_TEXT_NUMERIC: return "TextNumeric";
            case COLDATAFORMAT.DF_TEXT: return "Text";
            case COLDATAFORMAT.DF_TIME: return "Time";
            case COLDATAFORMAT.DF_DATE: return "Date";
            case COLDATAFORMAT.DF_MONTH: return "Month";
            case COLDATAFORMAT.DF_WEEKDAY: return "Weekday";
            default: return NumericDataType(format) != null ? "Numeric" : "Unknown";
        }
    }

    private static string NumericDataType(COLDATAFORMAT format)
    {
        switch (format)
        {
            case COLDATAFORMAT.DF_DOUBLE: return "Double";
            case COLDATAFORMAT.DF_FLOAT: return "Float";
            case COLDATAFORMAT.DF_SHORT: return "Int16";
            case COLDATAFORMAT.DF_LONG: return "Int32";
            case COLDATAFORMAT.DF_CHAR: return "Int8";
            case COLDATAFORMAT.DF_BYTE: return "UInt8";
            case COLDATAFORMAT.DF_USHORT: return "UInt16";
            case COLDATAFORMAT.DF_ULONG: return "UInt32";
            case COLDATAFORMAT.DF_COMPLEX: return "Complex";
            default: return null;
        }
    }

    private static string ColumnDisplayFormat(COLDATAFORMAT format, int displayFormat)
    {
        if (format == COLDATAFORMAT.DF_TIME)
            return displayFormat >= 0 && displayFormat < TimeDisplayFormats.Length ? TimeDisplayFormats[displayFormat] : null;
        if (format == COLDATAFORMAT.DF_MONTH || format == COLDATAFORMAT.DF_WEEKDAY)
        {
            string[] names = format == COLDATAFORMAT.DF_MONTH
                ? new[] { "Abbreviated month", "Full month", "First letter of month" }
                : new[] { "Abbreviated weekday", "Full weekday", "First letter of weekday" };
            return displayFormat >= 0 && displayFormat < names.Length ? names[displayFormat] : null;
        }
        if (format == COLDATAFORMAT.DF_DATE)
        {
            // The first date formats depend on the Windows locale; global custom
            // formats depend on Origin's settings, so do not guess their patterns.
            switch (displayFormat)
            {
                case 0: return "System short date";
                case 1: return "System long date";
                case 9: return "System short date HH:mm";
                case 10: return "System short date HH:mm:ss";
                case 11: return "yyMMdd";
                case 12: return "yyMMdd HH:mm";
                case 13: return "yyMMdd HH:mm:ss";
                case 14: return "yyMMdd HHmm";
                case 15: return "yyMMdd HHmmss";
                default: return null;
            }
        }
        if (format == COLDATAFORMAT.DF_TEXT_NUMERIC || NumericDataType(format) != null)
        {
            switch (displayFormat)
            {
                case 0: return "Decimal";
                case 1: return "Scientific";
                case 2: return "Engineering";
                case 3: return "Decimal with separators";
                case 4: return "Scientific";
                case 5: return "Custom";
                default: return null;
            }
        }
        return null;
    }

    private static object JsonValue(object value)
    {
        if (value == null || value == DBNull.Value) return null;
        if (value is double) return Number((double)value);
        if (value is float) return Number((float)value);
        if (value is string || value is bool || value is decimal ||
            value is byte || value is short || value is int || value is long) return value;
        return Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private static List<object> MatrixSheets(Page page)
    {
        var sheets = new List<object>();
        foreach (Layer layer in page.Layers)
        {
            MatrixSheet sheet = (MatrixSheet)layer;
            double x1, x2, y1, y2;
            if (!sheet.GetXY(out x1, out y1, out x2, out y2))
                throw new InvalidOperationException("Could not read XY range for " + page.Name + "/" + sheet.Name);
            var entry = new Dictionary<string, object> {
                { "name", sheet.Name }, { "longName", sheet.LongName },
                { "comment", sheet.GetStrProp("comments") }, { "rows", sheet.Rows }, { "columns", sheet.Cols },
                { "xyRange", new object[] { Number(x1), Number(x2), Number(y1), Number(y2) } }
            };
            AddConnector((OriginObject)sheet, entry);
            var objects = new List<object>();
            foreach (MatrixObject obj in sheet.MatrixObjects)
                objects.Add(new Dictionary<string, object> { { "name", obj.Name }, { "longName", obj.LongName },
                    { "units", obj.Units }, { "comments", obj.Comments } });
            entry["objects"] = objects;
            sheets.Add(entry);
        }
        return sheets;
    }

    private static List<object> GraphLayers(Page page)
    {
        var layers = new List<object>();
        int layerIndex = 0;
        foreach (Layer raw in page.Layers)
        {
            GraphLayer layer = (GraphLayer)raw;
            var axes = new Dictionary<string, object>();
            foreach (string axis in new[] { "x", "y" })
            {
                GraphObject label = layer.GraphObjects[axis == "x" ? "XB" : "YL"];
                axes[axis] = new Dictionary<string, object> {
                    { "title", label == null ? "" : label.Text },
                    { "from", Number(layer.GetNumProp(axis + ".from")) },
                    { "to", Number(layer.GetNumProp(axis + ".to")) },
                    { "step", Number(layer.GetNumProp(axis + ".inc")) },
                    { "scaleCode", Number(layer.GetNumProp(axis + ".type")) }
                };
            }
            var plots = new List<object>();
            int plotIndex = 0;
            foreach (DataPlot plot in layer.DataPlots)
            {
                string expr = String.Format(CultureInfo.InvariantCulture, "od_plot_range(\"{0}\", {1}, {2})$", page.Name, layerIndex, plotIndex++);
                string source = LabTalkString(expr);
                plots.Add(new Dictionary<string, object> { { "source", source }, { "dataset", plot.GetDatasetName() } });
            }
            var objects = new List<object>();
            foreach (GraphObject obj in layer.GraphObjects)
            {
                string text = obj.Text;
                if (!String.IsNullOrEmpty(text)) objects.Add(new Dictionary<string, object> { { "name", obj.Name }, { "text", text } });
            }
            layers.Add(new Dictionary<string, object> { { "name", layer.Name }, { "axes", axes },
                { "plots", plots }, { "objects", objects } });
            layerIndex++;
        }
        return layers;
    }

    private static List<object> LayoutObjects(string name)
    {
        var objects = new List<object>();
        foreach (string objectName in Names("od_layout_objects(\"" + name + "\")$"))
        {
            string info = LabTalkString("od_layout_object_info(\"" + name + "\", \"" + objectName + "\")$");
            int separator = info.IndexOf('|');
            if (separator < 0) throw new InvalidOperationException("Could not describe layout object " + name + "/" + objectName);
            objects.Add(new Dictionary<string, object> { { "name", objectName },
                { "type", info.Substring(0, separator) }, { "text", info.Substring(separator + 1) } });
        }
        return objects;
    }

    private static void WriteOutput(string target, string json, bool refresh)
    {
        string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, json + Environment.NewLine, new UTF8Encoding(false));
            if (refresh && File.Exists(target)) File.Replace(temporary, target, null);
            else File.Move(temporary, target);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
