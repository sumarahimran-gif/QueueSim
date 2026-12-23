using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml.Linq;
namespace QueueSim;

// An .xlsx file is a ZIP of XML files, so it can be read and written without extra libraries.
public static class XlsxFile
{
    static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static SortedDictionary<int, Dictionary<string, string>> ReadFirstSheet(Stream file)
    {
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        XDocument Load(string path)
        {
            var entry = zip.GetEntry(path) ?? throw new ArgumentException("Not a valid .xlsx file.");
            using var stream = entry.Open();
            return XDocument.Load(stream);
        }

        var shared = zip.GetEntry("xl/sharedStrings.xml") == null ? new List<string>()
            : Load("xl/sharedStrings.xml").Root.Elements(S + "si")
                .Select(si => string.Concat(si.Descendants(S + "t").Select(t => t.Value))).ToList();

        string id = Load("xl/workbook.xml").Descendants(S + "sheet").First().Attribute(R + "id").Value;
        string target = Load("xl/_rels/workbook.xml.rels").Root.Elements()
            .First(e => e.Attribute("Id").Value == id).Attribute("Target").Value.TrimStart('/');
        if (!target.StartsWith("xl/")) target = "xl/" + target;

        var rows = new SortedDictionary<int, Dictionary<string, string>>();
        foreach (var cell in Load(target).Descendants(S + "c"))
        {
            string address = cell.Attribute("r").Value;
            string column = new string(address.TakeWhile(char.IsLetter).ToArray());
            int row = int.Parse(address[column.Length..]);
            string type = cell.Attribute("t")?.Value;
            string value = type == "inlineStr"
                ? string.Concat(cell.Descendants(S + "t").Select(t => t.Value))
                : cell.Element(S + "v")?.Value ?? "";
            if (type == "s") value = shared[int.Parse(value)];
            if (!rows.ContainsKey(row)) rows[row] = new();
            rows[row][column] = value;
        }
        return rows;
    }

    public static byte[] Write(params (string Name, List<object[]> Rows)[] sheets)
    {
        var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            void Add(string path, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(xml);
            }
            const string pkg = "http://schemas.openxmlformats.org/package/2006/";
            const string type = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
            var overrides = new StringBuilder();
            var list = new StringBuilder();
            var rels = new StringBuilder();
            for (int i = 0; i < sheets.Length; i++)
            {
                int n = i + 1;
                overrides.Append($"<Override PartName=\"/xl/worksheets/sheet{n}.xml\" ContentType=\"{type}worksheet+xml\"/>");
                list.Append($"<sheet name=\"{sheets[i].Name}\" sheetId=\"{n}\" r:id=\"rId{n}\"/>");
                rels.Append($"<Relationship Id=\"rId{n}\" Type=\"{R}/worksheet\" Target=\"worksheets/sheet{n}.xml\"/>");
                var data = new StringBuilder($"<worksheet xmlns=\"{S}\"><sheetData>");
                foreach (var row in sheets[i].Rows)
                {
                    data.Append("<row>");
                    foreach (var v in row)
                        data.Append(v is string text
                            ? $"<c t=\"inlineStr\"><is><t>{SecurityElement.Escape(text)}</t></is></c>"
                            : $"<c><v>{Convert.ToString(v, CultureInfo.InvariantCulture)}</v></c>");
                    data.Append("</row>");
                }
                Add($"xl/worksheets/sheet{n}.xml", data.Append("</sheetData></worksheet>").ToString());
            }
            Add("[Content_Types].xml", $"<Types xmlns=\"{pkg}content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                $"<Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"{type}sheet.main+xml\"/>{overrides}</Types>");
            Add("_rels/.rels", $"<Relationships xmlns=\"{pkg}relationships\"><Relationship Id=\"rId1\" Type=\"{R}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add("xl/workbook.xml", $"<workbook xmlns=\"{S}\" xmlns:r=\"{R}\"><sheets>{list}</sheets></workbook>");
            Add("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"{pkg}relationships\">{rels}</Relationships>");
        }
        return memory.ToArray();
    }
}
