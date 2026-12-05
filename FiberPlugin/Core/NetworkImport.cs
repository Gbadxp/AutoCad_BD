using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using FiberPlugin.Models;

namespace FiberPlugin.Core
{
    /// <summary>O que um elemento do mapa da rede (KMZ/KML) vira no desenho, no Importar Rede.</summary>
    /// <remarks>
    /// Na ordem em que entram: os postes da base antes das caixas, para a caixa já achar o poste dela. Pole = postes do
    /// levantamento de campo (pontos de um arquivo POSTE), que ficam de fora: os postes vêm da base da Energisa.
    /// </remarks>
    public enum NetworkRole { Pop, BasePole, Ceo, Cto, Cable, Other, Pole }

    /// <summary>
    /// Elementos do mesmo tipo e da mesma origem (arquivo ou pasta do KMZ e, nos cabos, a cor da linha): a janela do
    /// Importar Rede mostra um por linha, para marcar o que entra e escolher o tipo do cabo.
    /// </summary>
    public sealed class NetworkGroup
    {
        public string Source { get; set; } = "";
        public NetworkRole Role { get; set; }

        /// <summary>Cor da linha no KML (aabbggrr), só nos cabos.</summary>
        public string? Color { get; set; }

        public List<KmlFeature> Features { get; } = new List<KmlFeature>();
        public bool Import { get; set; } = true;
        public bool Backbone { get; set; }

        /// <summary>Nome curto do cabo para os cabos do grupo que não dizem o número de fibras (escolhido na janela).</summary>
        public string? Cable { get; set; }

        public string Label => Color == null ? Source : $"{Source} · {NetworkImport.ColorName(Color)}";
    }

    /// <summary>
    /// Regras do Importar Rede que não dependem do AutoCAD: separa o que veio do KMZ/KML (POP, CEO, CTO, postes, cabos),
    /// lê o número de fibras e o número da caixa nos nomes e descrições, e confere área e cabos repetidos.
    /// </summary>
    public static class NetworkImport
    {
        public const double SamePlace = 2.0;  // m: CTO/CEO/POP a menos disso de uma já desenhada é a mesma
        public const double SamePath = 1.0;   // m: cabo com todos os vértices a menos disso de um já desenhado é o mesmo
        public const double DrawnPole = 5.0;  // m: poste da base a menos disso de um poste já desenhado não entra (vale o desenhado)
        public const double NearCable = 15.0; // m: "só perto dos cabos" pega os postes da base a até isso de um cabo

        public const double GlueTolerance = 12.0; // m: postes a até isso da linha do mapa entram no percurso do cabo
        private const double SamePoleSpot = 6.0;  // m ao longo da linha: dois postes mais perto que isso (lados da rua) → o mais perto da linha

        /// <summary>
        /// Percurso do cabo pelos postes ("ligado aos postes"): os postes a até <paramref name="tolerance"/> da linha do mapa,
        /// na ordem ao longo dela (de dois postes quase no mesmo ponto da linha, como os dos dois lados da rua, fica o mais
        /// perto dela, para o cabo não fazer zigue-zague). Esquina do mapa sem poste perto fica como vértice (o cálculo de
        /// esforço avisa SEM POSTE ali), e a ponta do mapa longe de poste também (o cabo chega até ela).
        /// </summary>
        /// <param name="onPoles">Quantos postes o percurso usa.</param>
        /// <remarks>
        /// Repete até o percurso parar de mudar: passando pelos postes, o cabo fica mais perto de outros postes da mesma rua.
        /// Assim ligar de novo um cabo já ligado, com os mesmos postes, dá o mesmo percurso (o Importar Rede pode rodar de
        /// novo sem mexer no que já está certo nem duplicar o cabo).
        /// </remarks>
        public static List<(double X, double Y)> RouteThroughPoles(IReadOnlyList<(double X, double Y)> line,
            IReadOnlyList<(double X, double Y)> poles, out int onPoles, double tolerance = GlueTolerance)
        {
            List<(double X, double Y)> route = RouteOnce(line, poles, out onPoles, tolerance);
            for (int i = 0; i < 6; i++)
            {
                List<(double X, double Y)> next = RouteOnce(route, poles, out int n, tolerance);
                if (SameRoute(next, route, 0.01)) break;
                route = next;
                onPoles = n;
            }
            return route;
        }

        private static List<(double X, double Y)> RouteOnce(IReadOnlyList<(double X, double Y)> line,
            IReadOnlyList<(double X, double Y)> poles, out int onPoles, double tolerance)
        {
            var stops = new List<(double Along, (double X, double Y) P, double Offset, bool Pole)>();
            double minX = line.Min(p => p.X) - tolerance, maxX = line.Max(p => p.X) + tolerance;
            double minY = line.Min(p => p.Y) - tolerance, maxY = line.Max(p => p.Y) + tolerance;
            foreach (var pole in poles)
            {
                if (pole.X < minX || pole.X > maxX || pole.Y < minY || pole.Y > maxY) continue;
                var (offset, along) = Project(pole, line);
                if (offset <= tolerance) stops.Add((along, pole, offset, true));
            }
            stops.Sort((a, b) => a.Along.CompareTo(b.Along));

            // Postes quase no mesmo ponto da linha: fica o mais perto dela
            var kept = new List<(double Along, (double X, double Y) P, double Offset, bool Pole)>();
            foreach (var s in stops)
            {
                if (kept.Count > 0 && s.Along - kept[kept.Count - 1].Along < SamePoleSpot)
                {
                    if (s.Offset < kept[kept.Count - 1].Offset) kept[kept.Count - 1] = s;
                    continue;
                }
                kept.Add(s);
            }
            onPoles = kept.Count;

            // Vértices do mapa (esquinas e pontas) sem poste perto ficam no percurso
            double acc = 0;
            for (int i = 0; i < line.Count; i++)
            {
                if (i > 0) acc += Distance(line[i - 1], line[i]);
                if (kept.Any(k => k.Pole && Distance(k.P, line[i]) <= tolerance)) continue;
                kept.Add((acc, line[i], 0, false));
            }
            var route = new List<(double X, double Y)>();
            foreach (var p in kept.OrderBy(k => k.Along).Select(k => k.P))
            {
                if (route.Count == 0 || Distance(route[route.Count - 1], p) > 0.01) route.Add(p); // Sem ponto repetido
            }
            return route;
        }

        private static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        /// <summary>Distância do ponto à linha e posição dele ao longo dela (m desde o começo).</summary>
        private static (double Offset, double Along) Project((double X, double Y) p, IReadOnlyList<(double X, double Y)> line)
        {
            double best = double.MaxValue, along = 0, acc = 0;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                double dx = line[i + 1].X - line[i].X, dy = line[i + 1].Y - line[i].Y, len2 = dx * dx + dy * dy, len = Math.Sqrt(len2);
                double t = len2 == 0 ? 0 : Math.Max(0, Math.Min(1, ((p.X - line[i].X) * dx + (p.Y - line[i].Y) * dy) / len2));
                double ex = line[i].X + t * dx - p.X, ey = line[i].Y + t * dy - p.Y, d = Math.Sqrt(ex * ex + ey * ey);
                if (d < best)
                {
                    best = d;
                    along = acc + t * len;
                }
                acc += len;
            }
            return (best, along);
        }

        /// <summary>Menor distância do ponto a um dos percursos (null se não houver percurso).</summary>
        public static double? DistanceToRoutes((double X, double Y) p, IEnumerable<IReadOnlyList<(double X, double Y)>> routes)
        {
            double best = double.MaxValue;
            foreach (IReadOnlyList<(double X, double Y)> r in routes)
            {
                for (int i = 0; i + 1 < r.Count; i++)
                {
                    double dx = r[i + 1].X - r[i].X, dy = r[i + 1].Y - r[i].Y, len2 = dx * dx + dy * dy;
                    double t = len2 == 0 ? 0 : Math.Max(0, Math.Min(1, ((p.X - r[i].X) * dx + (p.Y - r[i].Y) * dy) / len2));
                    double ex = r[i].X + t * dx - p.X, ey = r[i].Y + t * dy - p.Y;
                    best = Math.Min(best, ex * ex + ey * ey);
                }
            }
            return best == double.MaxValue ? (double?)null : Math.Sqrt(best);
        }

        /// <summary>Separa os elementos de cada arquivo em grupos, na ordem POP, CEO, CTO, cabos, outros e postes.</summary>
        public static List<NetworkGroup> Group(IEnumerable<(string File, List<KmlFeature> Features)> files)
        {
            var groups = new List<NetworkGroup>();
            var byKey = new Dictionary<string, NetworkGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var (file, features) in files)
            {
                string fileName = Path.GetFileNameWithoutExtension(file);
                foreach (KmlFeature feature in features)
                {
                    if (feature.Kind == KmlKind.Polygon) continue;
                    string source = SourceOf(fileName, feature.Folder);
                    NetworkRole role = RoleOf(source, feature);
                    string? color = role == NetworkRole.Cable ? feature.LineColor?.ToLowerInvariant() ?? "" : null;
                    string key = source + "|" + role + "|" + color;
                    if (!byKey.TryGetValue(key, out NetworkGroup? group))
                    {
                        group = new NetworkGroup
                        {
                            Source = source,
                            Role = role,
                            Color = color,
                            Import = role != NetworkRole.Pole, // Postes ficam de fora por enquanto
                            Backbone = role == NetworkRole.Cable && IsBackbone(source)
                        };
                        byKey[key] = group;
                        groups.Add(group);
                    }
                    group.Features.Add(feature);
                }
            }
            return groups.OrderBy(g => g.Role).ThenBy(g => g.Source, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(g => g.Features.Count).ToList();
        }

        /// <summary>Nome do grupo: o do arquivo e, se o KMZ tiver pastas com outro nome, a pasta.</summary>
        public static string SourceOf(string fileName, string folder)
        {
            if (folder.Length == 0 || Normalize(folder).Contains(Normalize(fileName))) return fileName;
            return fileName + " / " + folder;
        }

        /// <summary>Pelo nome do arquivo/pasta e, se ele não disser, pelo nome do elemento ("CTO-0001", "OLT").</summary>
        public static NetworkRole RoleOf(string source, KmlFeature feature)
        {
            if (feature.Kind == KmlKind.Line) return NetworkRole.Cable;
            return Classify(Normalize(source)) ?? Classify(Normalize(feature.Name)) ?? NetworkRole.Other;
        }

        private static NetworkRole? Classify(string text)
        {
            if (text.Contains("POSTE")) return NetworkRole.Pole;
            if (Word(text, "CTO") || text.Contains("ATENDIMENTO")) return NetworkRole.Cto;
            if (Word(text, "CEO") || text.Contains("EMENDA") || Word(text, "HUB")) return NetworkRole.Ceo;
            if (Word(text, "POP") || Word(text, "OLT")) return NetworkRole.Pop;
            return null;
        }

        public static bool IsBackbone(string source)
        {
            string text = Normalize(source);
            return text.Contains("BACKBONE") || text.Contains("BACKEBONE") || Word(text, "BKB") || text.Contains("TRONCO");
        }

        public static string RoleName(NetworkRole role) => role switch
        {
            NetworkRole.Pop => "POP",
            NetworkRole.Ceo => "CEO",
            NetworkRole.Cto => "CTO",
            NetworkRole.Cable => "Cabo",
            NetworkRole.BasePole => "Postes da base",
            NetworkRole.Pole => "Fica de fora",
            _ => "Ícone"
        };

        /// <summary>
        /// Número de fibras escrito no texto: "CABO DE 24", "OF.48", "CABO DE OF.12", "12FO", "06F.O", "12 fibras".
        /// "USA 17 - CABO DE 24" dá 24 (o 17 são as fibras usadas). Null se não disser.
        /// </summary>
        public static int? FibersIn(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string t = Normalize(text!);
            foreach (string pattern in new[]
            {
                @"(?<![A-Z])O\.?\s*F\.?\s*(\d{1,3})(?!\d)",       // OF.48, OF 12, O.F. 24
                @"(?<!\d)(\d{1,3})\s*F\.?\s*O(?![A-Z])",           // 12FO, 06F.O, 12 F.O
                @"(?<!\d)(\d{1,3})\s*FIBRAS?",                      // 12 fibras
                @"(?<![A-Z])CAB[A-Z]*\s+(?:DE\s+)?(\d{1,3})(?!\d)"  // CABO DE 24, CABIO DE 12, CABO 24
            })
            {
                Match m = Regex.Match(t, pattern);
                if (m.Success && int.TryParse(m.Groups[1].Value, out int n) && n >= 1 && n <= 288) return n;
            }
            return null;
        }

        /// <summary>Número no fim do nome ("CTO-SN-0005" → 5). Null se não terminar em número.</summary>
        public static int? NumberIn(string name)
        {
            Match m = Regex.Match(name.Trim(), @"(\d{1,5})$");
            return m.Success && int.TryParse(m.Groups[1].Value, out int n) && n > 0 ? n : (int?)null;
        }

        /// <summary>
        /// Tipo do cabo: pelo número de fibras da descrição ou do nome, quando o catálogo tem um cabo com esse número (da
        /// mesma linha do cabo escolhido para o grupo, se houver); senão, o cabo escolhido para o grupo.
        /// </summary>
        public static CableModel? CableFor(KmlFeature feature, NetworkGroup group, IList<CableModel> catalog, out bool byDescription)
        {
            CableModel? chosen = catalog.FirstOrDefault(c => c.ShortName.Equals(group.Cable ?? "", StringComparison.OrdinalIgnoreCase));
            int? fibers = FibersIn(feature.Description) ?? FibersIn(feature.Name);
            if (fibers != null)
            {
                List<CableModel> same = catalog.Where(c => FibersOf(c) == fibers).ToList();
                if (same.Count > 0)
                {
                    byDescription = true;
                    return same.FirstOrDefault(c => chosen != null && c.RatedSpanM == chosen.RatedSpanM) ?? same[0];
                }
            }
            byDescription = false;
            return chosen;
        }

        /// <summary>Cabo sugerido para o grupo: o com as fibras do nome do arquivo ("Cabo 12FO"); senão, o primeiro do catálogo.</summary>
        public static CableModel? DefaultCable(NetworkGroup group, IList<CableModel> catalog)
        {
            int? fibers = FibersIn(group.Source);
            return (fibers != null ? catalog.FirstOrDefault(c => FibersOf(c) == fibers) : null) ?? catalog.FirstOrDefault();
        }

        public static int? FibersOf(CableModel cable) => cable.Fibers ?? CableModel.FibersFromName(cable.ShortName);

        /// <summary>O elemento tem algum pedaço dentro do retângulo (ponto dentro, ou linha que entra nele).</summary>
        public static bool Touches(IList<(double X, double Y)> points, double minX, double minY, double maxX, double maxY)
        {
            bool Inside((double X, double Y) p) => p.X >= minX && p.X <= maxX && p.Y >= minY && p.Y <= maxY;
            if (points.Any(Inside)) return true;
            for (int i = 0; i + 1 < points.Count; i++)
            {
                if (SegmentCrosses(points[i], points[i + 1], minX, minY, maxX, maxY)) return true;
            }
            return false;
        }

        /// <summary>Recorte de Liang-Barsky: o segmento passa pelo retângulo.</summary>
        private static bool SegmentCrosses((double X, double Y) a, (double X, double Y) b, double minX, double minY, double maxX, double maxY)
        {
            double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y;
            foreach (var (p, q) in new[] { (-dx, a.X - minX), (dx, maxX - a.X), (-dy, a.Y - minY), (dy, maxY - a.Y) })
            {
                if (p == 0)
                {
                    if (q < 0) return false;
                    continue;
                }
                double r = q / p;
                if (p < 0)
                {
                    if (r > t1) return false;
                    if (r > t0) t0 = r;
                }
                else
                {
                    if (r < t0) return false;
                    if (r < t1) t1 = r;
                }
            }
            return true;
        }

        /// <summary>Os dois percursos têm os mesmos vértices (em qualquer sentido), a menos de <paramref name="tolerance"/> m.</summary>
        public static bool SameRoute(IList<(double X, double Y)> a, IList<(double X, double Y)> b, double tolerance = SamePath)
        {
            if (a.Count != b.Count || a.Count == 0) return false;
            bool Matches(bool reversed)
            {
                for (int i = 0; i < a.Count; i++)
                {
                    var p = a[i];
                    var q = reversed ? b[b.Count - 1 - i] : b[i];
                    if (Math.Abs(p.X - q.X) > tolerance || Math.Abs(p.Y - q.Y) > tolerance) return false;
                }
                return true;
            }
            return Matches(false) || Matches(true);
        }

        /// <summary>Nome da cor do KML (aabbggrr): a mais parecida de uma lista de cores comuns ("verde", "azul-claro"...).</summary>
        public static string ColorName(string? kml)
        {
            if (kml == null || kml.Length != 8 || !uint.TryParse(kml, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
                return "sem cor";
            int r = (int)(v & 0xFF), g = (int)((v >> 8) & 0xFF), b = (int)((v >> 16) & 0xFF);
            var names = new (string Name, int R, int G, int B)[]
            {
                ("vermelho", 220, 30, 30), ("laranja", 255, 140, 0), ("amarelo", 255, 230, 0), ("verde", 0, 200, 0),
                ("ciano", 0, 230, 230), ("azul-claro", 0, 170, 255), ("azul", 0, 0, 255), ("roxo", 150, 0, 255),
                ("rosa", 255, 0, 170), ("branco", 255, 255, 255), ("cinza", 128, 128, 128), ("preto", 0, 0, 0),
                ("marrom", 140, 80, 20)
            };
            return names.OrderBy(n => (n.R - r) * (n.R - r) + (n.G - g) * (n.G - g) + (n.B - b) * (n.B - b)).First().Name;
        }

        /// <summary>Maiúsculas e sem acento, para comparar nomes ("Conceição" → "CONCEICAO").</summary>
        public static string Normalize(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (char c in text.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            }
            return sb.ToString().ToUpperInvariant();
        }

        /// <summary>A palavra aparece sozinha (não colada a outras letras): "05_CAIXA_CTO" tem CTO, "PROJETO" não.</summary>
        private static bool Word(string text, string word) => Regex.IsMatch(text, $"(?<![A-Z]){word}(?![A-Z])");
    }
}
