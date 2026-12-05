using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using FiberPlugin.Core;
using FiberPlugin.Models;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace FiberPlugin.Commands
{
    /// <summary>
    /// Importar Rede: desenha a rede de um mapa KMZ/KML (um arquivo por tipo, como os pacotes exportados de sistemas de rede, ou um KMZ com
    /// pastas) com os elementos do plugin: POP, CEO, CTO e cabos. Comando à parte do Importar KML, que continua como era.
    /// Os postes ficam de fora por enquanto. Dá para importar por partes: o que já está no desenho não entra de novo.
    /// </summary>
    public class NetworkImportCommand
    {
        private const string Command = "FIBRA_IMPORTAR_REDE";
        private const string PopLayer = "FIBRA_POP";
        private const string OtherLayer = "FIBRA_MAPA_PONTOS"; // Pontos do mapa que não são POP, caixa nem poste
        private const double PopSize = 4.0; // m, na escala 1:1000

        [CommandMethod(Command)]
        public void Import()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            if (!CadHelpers.InModelSpace(ed, db)) return;

            string[]? paths = AskFiles();
            if (paths == null) return;

            // Leitura: um arquivo com problema não impede os outros
            var files = new List<(string File, List<KmlFeature> Features)>();
            foreach (string path in paths)
            {
                try
                {
                    files.Add((path, Kml.Read(path)));
                }
                catch (System.Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException ||
                                                  ex is System.Xml.XmlException)
                {
                    ed.WriteMessage($"\n[ERRO]: Não foi possível ler {Path.GetFileName(path)} ({ex.Message}).");
                }
            }
            List<NetworkGroup> groups = NetworkImport.Group(files);
            List<KmlFeature> all = groups.SelectMany(g => g.Features).ToList();
            if (all.Count == 0)
            {
                ed.WriteMessage("\n[AVISO]: Os arquivos não têm pontos nem linhas.");
                return;
            }

            // Zona do desenho; sem ela, a do primeiro elemento (gravada só na hora de desenhar)
            UtmSettings? projectZone = UtmZone.Get(db);
            (double Lon, double Lat) first = all[0].Coords[0];
            UtmSettings utm = projectZone ?? new UtmSettings { Zone = UtmZone.ZoneFor(first.Lon), South = first.Lat < 0 };
            double center = utm.Zone * 6 - 183;
            int outside = all.SelectMany(f => f.Coords).Count(c => Math.Abs(c.Lon - center) > 4);
            if (outside > 0) ed.WriteMessage($"\n[AVISO]: {outside} coordenada(s) bem fora da zona {utm.Zone}: confira se o mapa é desta região.");

            var coords = new Dictionary<KmlFeature, List<(double X, double Y)>>();
            foreach (KmlFeature f in all)
            {
                coords[f] = f.Coords.Select(c => UtmZone.FromGeographic(c.Lat, c.Lon, utm.Zone, utm.South)).ToList();
            }

            // Tipo dos cabos de cada grupo (sugerido), escolhido na janela
            List<CableModel> catalog = groups.Any(g => g.Role == NetworkRole.Cable) ? CableProvider.GetCables(ed) : new List<CableModel>();
            foreach (NetworkGroup g in groups.Where(g => g.Role == NetworkRole.Cable)) g.Cable = NetworkImport.DefaultCable(g, catalog)?.ShortName;
            if (groups.Any(g => g.Role == NetworkRole.Cable) && catalog.Count == 0)
            {
                foreach (NetworkGroup g in groups.Where(g => g.Role == NetworkRole.Cable)) g.Import = false;
            }

            Func<KmlFeature, bool> inArea;
            (double MinX, double MinY, double MaxX, double MaxY)? area;
            string fileList = paths.Length == 1 ? Path.GetFileName(paths[0]) : $"{paths.Length} arquivos de {Path.GetFileName(Path.GetDirectoryName(paths[0]))}";
            using (var form = new UI.NetworkImportForm(groups, catalog.Select(c => c.ShortName).ToList(), coords, fileList))
            {
                form.PickInDrawing = () => Pick(ed, form);
                if (AcApp.ShowModalDialog(form) != System.Windows.Forms.DialogResult.OK) return;
                area = form.Area;
                inArea = form.InArea;
            }

            var chosen = groups.Where(g => g.Import && g.Role != NetworkRole.Pole)
                .Select(g => (Group: g, Features: g.Features.Where(inArea).ToList()))
                .Where(x => x.Features.Count > 0).ToList();
            if (chosen.Count == 0) return;

            // Bloco das caixas: o do BLOCOS.dwg; com mais de um modelo, escolhido uma vez para cada tipo
            var boxBlocks = new Dictionary<string, (ObjectId Id, double Scale, Vector3d Offset)>();
            foreach (string kind in chosen.Select(x => x.Group.Role).Distinct().Where(r => r == NetworkRole.Cto || r == NetworkRole.Ceo)
                         .Select(r => r == NetworkRole.Cto ? BlockCategories.Cto : BlockCategories.Ceo))
            {
                List<BlockEntry> blocks = BlockCategories.Blocks(kind);
                if (blocks.Count == 0)
                {
                    BlockInsertHelpers.ReportMissing(ed, kind);
                    continue;
                }
                string? blockName = BlockInsertHelpers.ChooseBlock(blocks, $"Importar Rede: bloco da {kind}", Command);
                if (blockName == null) return;
                ObjectId blockId = BlockInsertHelpers.LoadBlock(ed, db, blockName);
                if (blockId.IsNull) continue;
                double symbolSize = FiberSettings.BoxSymbolSize * DrawingScale.Factor(db, ScaleItem.BoxIcon);
                var (scale, offset) = BlockInsertHelpers.FitSymbol(db, blockId, symbolSize);
                boxBlocks[kind] = (blockId, scale, offset);
            }

            var result = Draw(doc, chosen, coords, catalog, boxBlocks, utm, projectZone == null);
            Report(ed, result, groups, utm, projectZone == null);

            // Zoom no que entrou (na área marcada, ou em tudo o que foi lido)
            var pts = area is { } a
                ? new List<(double X, double Y)> { (a.MinX, a.MinY), (a.MaxX, a.MaxY) }
                : chosen.SelectMany(x => x.Features).SelectMany(f => coords[f]).ToList();
            if (pts.Count > 0 && result.Total > 0)
            {
                doc.SendStringToExecute(FormattableString.Invariant(
                    $"_.ZOOM _W *{pts.Min(p => p.X):F3},{pts.Min(p => p.Y):F3} *{pts.Max(p => p.X):F3},{pts.Max(p => p.Y):F3} "), true, false, false);
            }
        }

        /// <summary>O que entrou, o que já estava no desenho e o que precisou de ajuste, para o resumo.</summary>
        private sealed class ImportResult
        {
            public int Pops, Ceos, Ctos, Cables, Icons;
            public double CableMeters;
            public int SamePlace, SameCable, Renumbered, NoBlock, CableByDescription;
            public List<string> MissingFibers = new List<string>(); // "48 fibras (CABO-0076)"
            public int Total => Pops + Ceos + Ctos + Cables + Icons;
        }

        private static ImportResult Draw(Document doc, List<(NetworkGroup Group, List<KmlFeature> Features)> chosen,
            Dictionary<KmlFeature, List<(double X, double Y)>> coords, List<CableModel> catalog,
            Dictionary<string, (ObjectId Id, double Scale, Vector3d Offset)> boxBlocks, UtmSettings utm, bool setZone)
        {
            Database db = doc.Database;
            var result = new ImportResult();
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTableRecord space = CadHelpers.OpenModelSpace(tr, db, OpenMode.ForWrite);
                if (setZone) UtmZone.Set(tr, db, utm);

                // O que já está no desenho: caixas, postes (para o vínculo da caixa), cabos e POP
                List<BoxInfo> boxes = Boxes.Collect(tr, space);
                List<PoleInfo> poles = Poles.Collect(tr, space);
                var used = new Dictionary<string, HashSet<int>>
                {
                    [BlockCategories.Cto] = new HashSet<int>(boxes.Where(b => b.Data.Kind == BlockCategories.Cto).Select(b => b.Data.Number)),
                    [BlockCategories.Ceo] = new HashSet<int>(boxes.Where(b => b.Data.Kind == BlockCategories.Ceo).Select(b => b.Data.Number))
                };
                var boxPlaces = boxes.Select(b => (b.Data.Kind, b.Position)).ToList();
                var routes = new List<IReadOnlyList<(double X, double Y)>>();
                var marks = new List<(string Layer, Point3d Position)>(); // POP e outros pontos já importados
                foreach (ObjectId id in space)
                {
                    DBObject obj = tr.GetObject(id, OpenMode.ForRead);
                    if (obj is Polyline poly && XDataTags.GetCableName(poly) != null) routes.Add(CableDrawing.Path(poly));
                    else if (obj is BlockReference mark && (mark.Layer.Equals(PopLayer, StringComparison.OrdinalIgnoreCase) ||
                                                            mark.Layer.Equals(OtherLayer, StringComparison.OrdinalIgnoreCase)))
                        marks.Add((mark.Layer, mark.Position));
                }
                bool Marked(string layer, Point3d p) => marks.Any(m => m.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase) &&
                                                                       m.Position.DistanceTo(p) <= NetworkImport.SamePlace);
                bool BoxThere(string kind, Point3d p) => boxPlaces.Any(b => b.Kind == kind && b.Position.DistanceTo(p) <= NetworkImport.SamePlace);

                // Números das caixas: primeiro os que vêm no nome do mapa (CTO-SN-0005 → 5), se ainda estiverem livres;
                // depois, as sem número (ou com número já usado) pegam os livres. Assim uma caixa sem número não toma o
                // número de outra que vem depois no arquivo.
                var numbers = new Dictionary<KmlFeature, int>();
                foreach (var (kind, role) in new[] { (BlockCategories.Cto, NetworkRole.Cto), (BlockCategories.Ceo, NetworkRole.Ceo) })
                {
                    List<KmlFeature> fresh = chosen.Where(x => x.Group.Role == role).SelectMany(x => x.Features)
                        .Where(f => !BoxThere(kind, Point(coords[f]))).ToList();
                    foreach (KmlFeature f in fresh)
                    {
                        if (NetworkImport.NumberIn(f.Name) is int w && used[kind].Add(w)) numbers[f] = w;
                    }
                    foreach (KmlFeature f in fresh.Where(f => !numbers.ContainsKey(f)))
                    {
                        int n = Poles.NextFree(used[kind], 1);
                        used[kind].Add(n);
                        numbers[f] = n;
                    }
                }

                double scale = DrawingScale.Factor(db);
                foreach (var (group, features) in chosen)
                {
                    foreach (KmlFeature f in features)
                    {
                        List<(double X, double Y)> xy = coords[f];
                        Point3d point = Point(xy);
                        switch (group.Role)
                        {
                            case NetworkRole.Pop:
                                if (Marked(PopLayer, point)) { result.SamePlace++; break; }
                                DrawMark(tr, db, space, point, f.Name, scale, IconShapes.House, PopLayer);
                                marks.Add((PopLayer, point));
                                result.Pops++;
                                break;

                            case NetworkRole.Cto:
                            case NetworkRole.Ceo:
                                string kind = group.Role == NetworkRole.Cto ? BlockCategories.Cto : BlockCategories.Ceo;
                                if (!boxBlocks.TryGetValue(kind, out var block)) { result.NoBlock++; break; }
                                // Já no desenho, ou repetida no próprio mapa (mesmo lugar): não entra de novo
                                if (BoxThere(kind, point) || !numbers.TryGetValue(f, out int number)) { result.SamePlace++; break; }
                                if (NetworkImport.NumberIn(f.Name) != number) result.Renumbered++;
                                var data = new BoxData
                                {
                                    Kind = kind,
                                    Number = number,
                                    PoleHandle = Poles.Nearest(poles, point, FiberSettings.PoleLinkRadius)?.Id.Handle.ToString() ?? ""
                                };
                                BlockReference br = CadHelpers.InsertBlock(tr, space, block.Id, point - block.Offset, 0, null,
                                    tag => CadHelpers.IsTag(tag, CadHelpers.NumberTags) ? data.Id : null, block.Scale);
                                XDataTags.TagBox(tr, db, br, data);
                                PoleLabels.PlaceBox(tr, db, space, br, data, PoleLabels.NewBlock);
                                boxPlaces.Add((kind, point));
                                if (kind == BlockCategories.Cto) result.Ctos++;
                                else result.Ceos++;
                                break;

                            case NetworkRole.Cable:
                                if (xy.Count < 2) break;
                                if (routes.Any(r => NetworkImport.SameRoute(r.ToList(), xy))) { result.SameCable++; break; }
                                CableModel? cable = NetworkImport.CableFor(f, group, catalog, out bool byDescription);
                                if (cable == null) break;
                                if (byDescription) result.CableByDescription++;
                                else if ((NetworkImport.FibersIn(f.Description) ?? NetworkImport.FibersIn(f.Name)) is int fibers)
                                    result.MissingFibers.Add($"{fibers} fibras ({(f.Name.Length > 0 ? f.Name : "sem nome")})");
                                result.CableMeters += DrawCable(tr, db, space, xy, cable, group.Backbone);
                                routes.Add(xy);
                                result.Cables++;
                                break;

                            case NetworkRole.Other:
                                if (Marked(OtherLayer, point)) { result.SamePlace++; break; }
                                DrawMark(tr, db, space, point, f.Name, scale, IconShapes.Point, OtherLayer);
                                marks.Add((OtherLayer, point));
                                result.Icons++;
                                break;
                        }
                    }
                }
                tr.Commit();
            }
            return result;
        }

        private static Point3d Point(List<(double X, double Y)> xy) => new Point3d(xy[0].X, xy[0].Y, 0);

        /// <summary>POP (casa vermelha com o nome do lado) ou outro ponto do mapa (com o nome), numa layer própria.</summary>
        private static void DrawMark(Transaction tr, Database db, BlockTableRecord space, Point3d point, string name, double scale,
            string shape, string layer)
        {
            CadHelpers.EnsureLayer(tr, db, layer, (short)(shape == IconShapes.House ? 1 : 7));
            CadHelpers.Append(tr, space, new BlockReference(point, KmlSymbols.Ensure(tr, db, shape))
            {
                Layer = layer,
                ScaleFactors = new Scale3d(PopSize * scale)
            });
            if (name.Length == 0) return;
            double height = DrawingScale.TextHeight(db, ScaleItem.BoxText);
            CadHelpers.AddText(tr, space, point + new Vector3d(PopSize * scale * 0.7, 0, 0), CadHelpers.MTextLiteral(name), 0,
                AttachmentPoint.MiddleLeft, layer, height);
        }

        /// <summary>
        /// Cabo do plugin pelo percurso do mapa (sem os postes: vértice onde o mapa tem vértice), com o nome do cabo e a
        /// metragem total no trecho mais longo. Retorna o comprimento.
        /// </summary>
        private static double DrawCable(Transaction tr, Database db, BlockTableRecord space, List<(double X, double Y)> xy,
            CableModel cable, bool backbone)
        {
            string layer = CableDrawing.LayerFor(cable, backbone);
            CadHelpers.EnsureLayer(tr, db, layer, CableDrawing.StyleFor(cable, backbone: backbone));
            var poly = new Polyline { Layer = layer };
            for (int i = 0; i < xy.Count; i++) poly.AddVertexAt(i, new Point2d(xy[i].X, xy[i].Y), 0, 0, 0);
            if (backbone) poly.ConstantWidth = CableDrawing.BackboneWidth * DrawingScale.Factor(db, ScaleItem.CableText);
            CadHelpers.Append(tr, space, poly);
            XDataTags.TagCable(tr, db, poly, cable.ShortName, backbone);

            // Nome e metragem total no trecho mais longo, como os textos do Lançar Cabo
            int longest = Enumerable.Range(0, xy.Count - 1)
                .OrderByDescending(i => Math.Pow(xy[i + 1].X - xy[i].X, 2) + Math.Pow(xy[i + 1].Y - xy[i].Y, 2)).First();
            var p1 = new Point3d(xy[longest].X, xy[longest].Y, 0);
            var p2 = new Point3d(xy[longest + 1].X, xy[longest + 1].Y, 0);
            if (p1.DistanceTo(p2) > 1e-6)
            {
                double gap = DrawingScale.LabelGap(db, ScaleItem.CableText);
                double height = DrawingScale.TextHeight(db, ScaleItem.CableText);
                var mid = new Point3d((p1.X + p2.X) / 2, (p1.Y + p2.Y) / 2, 0);
                double angle = CadHelpers.ReadableAngle(Math.Atan2(p2.Y - p1.Y, p2.X - p1.X));
                var up = new Vector3d(-Math.Sin(angle), Math.Cos(angle), 0) * gap;
                CadHelpers.AddText(tr, space, mid + up, cable.ShortName, angle, AttachmentPoint.BottomCenter, layer, height);
                CadHelpers.AddText(tr, space, mid - up, $"{poly.Length:F1}m", angle, AttachmentPoint.TopCenter, layer, height);
            }
            return poly.Length;
        }

        private static void Report(Editor ed, ImportResult r, List<NetworkGroup> groups, UtmSettings utm, bool zoneSet)
        {
            if (zoneSet) ed.WriteMessage($"\n[INFO]: Zona UTM do projeto definida pelo mapa: {utm.Zone} {(utm.South ? "Sul" : "Norte")} (troca em Configuração de Projeto).");
            var parts = new List<string>();
            if (r.Pops > 0) parts.Add($"{r.Pops} POP");
            if (r.Ceos > 0) parts.Add($"{r.Ceos} CEO");
            if (r.Ctos > 0) parts.Add($"{r.Ctos} CTO");
            if (r.Cables > 0) parts.Add($"{r.Cables} cabo(s) ({r.CableMeters / 1000:F2} km)");
            if (r.Icons > 0) parts.Add($"{r.Icons} outro(s) ponto(s)");
            ed.WriteMessage(parts.Count > 0
                ? "\n[SUCESSO]: Importado: " + string.Join(", ", parts) + "."
                : "\n[INFO]: Nada novo para desenhar.");
            if (r.SamePlace + r.SameCable > 0)
                ed.WriteMessage($"\n[INFO]: Já estavam no desenho e não entraram de novo: {r.SamePlace} caixa(s)/POP e {r.SameCable} cabo(s).");
            if (r.Renumbered > 0)
                ed.WriteMessage($"\n[INFO]: {r.Renumbered} caixa(s) sem número no nome do mapa (ou com número já usado) receberam o próximo número livre.");
            if (r.Cables > 0)
                ed.WriteMessage($"\n[INFO]: Tipo dos cabos: {r.CableByDescription} pela descrição do mapa (ex.: \"CABO DE 24\"), " +
                                $"{r.Cables - r.CableByDescription} pelo cabo escolhido para o grupo.");
            if (r.MissingFibers.Count > 0)
                ed.WriteMessage($"\n[AVISO]: O catálogo não tem cabo com estas fibras, e eles entraram com o cabo do grupo (troque com Trocar Cabo " +
                                $"ou cadastre o cabo em Configurações > Cabos): {string.Join(", ", r.MissingFibers.Take(8))}" +
                                (r.MissingFibers.Count > 8 ? "..." : "") + ".");
            if (r.NoBlock > 0) ed.WriteMessage($"\n[AVISO]: {r.NoBlock} caixa(s) ficaram de fora: não há bloco de CTO/CEO no BLOCOS.dwg.");
            int poles = groups.Where(g => g.Role == NetworkRole.Pole).Sum(g => g.Features.Count);
            if (poles > 0) ed.WriteMessage($"\n[INFO]: {poles} poste(s) do mapa ficaram de fora (a importação dos postes fica para depois).");
            if (r.Cables > 0)
                ed.WriteMessage("\n[INFO]: Os cabos seguem o traçado do mapa, sem passar pelos postes: a metragem é a total de cada cabo; " +
                                "esforço e metragem vão a vão ficam para quando os postes entrarem.");
        }

        /// <summary>Arquivos do mapa: um ou vários KML/KMZ (ex.: todos os de uma pasta do pacote, de uma vez). Null se cancelar.</summary>
        private static string[]? AskFiles()
        {
            using (var ofd = new System.Windows.Forms.OpenFileDialog
            {
                Title = "Importar Rede: escolha os arquivos do mapa (pode marcar vários)",
                Filter = "Google Earth (*.kml;*.kmz)|*.kml;*.kmz",
                Multiselect = true
            })
            {
                return ofd.ShowDialog() == System.Windows.Forms.DialogResult.OK && ofd.FileNames.Length > 0 ? ofd.FileNames : null;
            }
        }

        /// <summary>Botão "Marcar no desenho": esconde a janela enquanto o usuário clica os dois cantos da parte.</summary>
        private static (double X1, double Y1, double X2, double Y2)? Pick(Editor ed, System.Windows.Forms.Form form)
        {
            using (EditorUserInteraction interaction = ed.StartUserInteraction(form))
            {
                PromptPointResult first = ed.GetPoint("\nPrimeiro canto da parte a importar: ");
                if (first.Status != PromptStatus.OK) return null;
                PromptPointResult second = ed.GetCorner("\nCanto oposto: ", first.Value);
                if (second.Status != PromptStatus.OK) return null;
                Matrix3d ucs = ed.CurrentUserCoordinateSystem;
                Point3d a = first.Value.TransformBy(ucs), b = second.Value.TransformBy(ucs);
                interaction.End();
                form.Focus();
                return (a.X, a.Y, b.X, b.Y);
            }
        }
    }
}
