using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace FiberPlugin.Core
{
    /// <summary>
    /// Base de postes da Energisa em KMZ/KML (MUB): cada poste é um ponto sem nome, com os dados no ExtendedData (ID,
    /// TIPO_DE_PO, HEIGHT, ESFORÇO, MATERIAL_1, CÓDIGO_DO_ "DT11/400"...). O arquivo é grande (100 mil postes ou mais,
    /// mais de 100 MB de KML): é lido aos poucos, guardando só os postes de uma área, sem carregar o arquivo inteiro.
    /// </summary>
    public static class PoleBase
    {
        // Campos que só a base de postes tem (comparados sem acento e em maiúsculas)
        private static readonly string[] Marks = { "CODIGO_DO_", "TIPO_DE_PO", "ESFORCO", "MATERIAL_1" };

        /// <summary>O arquivo é uma base de postes: os primeiros campos do ExtendedData (ou do Schema) são os da base.</summary>
        public static bool IsPoleBase(string path)
        {
            try
            {
                using (Stream stream = OpenKml(path, out IDisposable? owner))
                using (owner)
                using (XmlReader reader = XmlReader.Create(stream, Settings))
                {
                    int found = 0, nodes = 0;
                    while (reader.Read() && nodes++ < 200_000)
                    {
                        if (reader.NodeType != XmlNodeType.Element) continue;
                        if (reader.LocalName is "SimpleField" or "SimpleData" or "Data" &&
                            reader.GetAttribute("name") is string name && Marks.Contains(Key(name)))
                        {
                            if (++found >= 2) return true;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is XmlException || ex is UnauthorizedAccessException)
            {
            }
            return false;
        }

        /// <summary>
        /// Postes da base dentro do retângulo (em graus), como pontos do KML com os campos em Data. <paramref name="total"/> =
        /// quantos postes o arquivo tem ao todo.
        /// </summary>
        public static List<KmlFeature> Read(string path, double minLon, double minLat, double maxLon, double maxLat, out int total)
        {
            var poles = new List<KmlFeature>();
            total = 0;
            using (Stream stream = OpenKml(path, out IDisposable? owner))
            using (owner)
            using (XmlReader reader = XmlReader.Create(stream, Settings))
            {
                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Placemark") continue;

                    // Um poste por vez: o Placemark (pequeno) vira XElement; o arquivo inteiro nunca fica na memória
                    XElement placemark;
                    using (XmlReader subtree = reader.ReadSubtree()) placemark = XElement.Load(subtree);
                    XElement? coordinates = placemark.Descendants().FirstOrDefault(e => e.Name.LocalName == "Point")?
                        .Elements().FirstOrDefault(e => e.Name.LocalName == "coordinates");
                    if (coordinates == null || FirstCoordinate(coordinates.Value) is not { } p) continue; // Zona (polígono) etc.

                    var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (XElement e in placemark.Descendants())
                    {
                        if (e.Attribute("name")?.Value is not string field) continue;
                        if (e.Name.LocalName == "SimpleData") data[Key(field)] = e.Value.Trim();
                        else if (e.Name.LocalName == "Data")
                            data[Key(field)] = e.Elements().FirstOrDefault(v => v.Name.LocalName == "value")?.Value.Trim() ?? "";
                    }
                    if (data.Count == 0) continue;
                    total++;
                    if (p.Lon < minLon || p.Lon > maxLon || p.Lat < minLat || p.Lat > maxLat) continue;
                    var feature = new KmlFeature { Kind = KmlKind.Point, Name = Field(data, "ID"), Description = Code(data), Data = data };
                    feature.Coords.Add(p);
                    poles.Add(feature);
                }
            }
            return poles;
        }

        /// <summary>
        /// Dados do poste para o plugin: Duplo T ou Circular, altura, esforço nominal em daN e ID da Energisa. Poste de
        /// madeira (esforço "Leve", "Médio", "Pesado"), ou sem esforço em número, fica sem esforço: o cálculo mostra "SEM
        /// NOMINAL" e o texto mostra o material ("11/MADEIRA"). Null se não der para saber a altura.
        /// </summary>
        public static PoleData? ToPole(KmlFeature feature)
        {
            Dictionary<string, string> d = feature.Data ?? new Dictionary<string, string>();
            string code = Code(d);
            string shape = NetworkImport.Normalize(Field(d, "TIPO_DE_PO"));
            string type = shape.Contains("DUPLO") ? PoleData.DoubleT
                : shape.Contains("CIRC") || shape.Contains("RETANG") ? PoleData.Circular
                : NetworkImport.Normalize(Field(d, "TYPE")) == "DT" || NetworkImport.Normalize(code).StartsWith("DT") ? PoleData.DoubleT
                : PoleData.Circular;

            Match fromCode = Regex.Match(code, @"(\d+(?:[.,]\d+)?)\s*/\s*([^\s]+)");
            double height = Number(Field(d, "HEIGHT")) ?? (fromCode.Success ? Number(fromCode.Groups[1].Value) : null) ?? 0;
            if (height <= 0) return null;

            string material = NetworkImport.Normalize(Field(d, "MATERIAL_1"));
            double effort = Number(Field(d, "ESFORCO")) ?? (fromCode.Success ? Number(fromCode.Groups[2].Value) : null) ?? 0;
            if (material.Contains("MADEIRA")) effort = 0; // Madeira: não tem como saber o esforço
            return new PoleData
            {
                Type = type,
                HeightM = height,
                EffortDaN = effort,
                EnergisaId = Id(Field(d, "ID")),
                Material = effort > 0 ? "" : material.Length > 0 ? material : "SEM ESFORÇO"
            };
        }

        /// <summary>"DT11/400" (CÓDIGO_DO_), ou montado do tipo, altura e esforço.</summary>
        public static string Code(Dictionary<string, string> d)
        {
            string code = Field(d, "CODIGO_DO_");
            return code.Length > 0 ? code : $"{Field(d, "TYPE")}{Field(d, "HEIGHT")}/{Field(d, "ESFORCO")}".Trim('/');
        }

        /// <summary>ID sem o ".0" do campo numérico ("45985048.0" → "45985048").</summary>
        private static string Id(string id) =>
            double.TryParse(id, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v == Math.Floor(v) && v < 1e15
                ? v.ToString("0", CultureInfo.InvariantCulture)
                : id;

        private static double? Number(string text)
        {
            string t = text.Trim().Replace(',', '.');
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 ? v : (double?)null;
        }

        private static string Field(Dictionary<string, string> d, string key) => d.TryGetValue(key, out string? v) ? v : "";

        /// <summary>Nome do campo sem acento e em maiúsculas ("CÓDIGO_DO_" → "CODIGO_DO_", "ESFORÇO" → "ESFORCO").</summary>
        private static string Key(string name) => NetworkImport.Normalize(name.Trim());

        private static (double Lon, double Lat)? FirstCoordinate(string text)
        {
            string first = text.Trim().Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            string[] parts = first.Split(',');
            return parts.Length >= 2 &&
                   double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double lon) &&
                   double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
                ? (lon, lat)
                : null;
        }

        private static readonly XmlReaderSettings Settings = new XmlReaderSettings
        {
            IgnoreWhitespace = true,
            IgnoreComments = true,
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null
        };

        /// <summary>O KML (ou o doc.kml de dentro do KMZ) para ler aos poucos; <paramref name="owner"/> fecha o KMZ.</summary>
        private static Stream OpenKml(string path, out IDisposable? owner)
        {
            owner = null;
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            if (!Path.GetExtension(path).Equals(".kmz", StringComparison.OrdinalIgnoreCase)) return file;
            try
            {
                var zip = new ZipArchive(file, ZipArchiveMode.Read);
                ZipArchiveEntry entry = zip.Entries.FirstOrDefault(e => e.FullName.Equals("doc.kml", StringComparison.OrdinalIgnoreCase))
                    ?? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".kml", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("O KMZ não tem nenhum arquivo .kml dentro.");
                owner = zip;
                return entry.Open();
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }
    }
}
