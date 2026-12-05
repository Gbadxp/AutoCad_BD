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

            // A base de postes da Energisa (arquivo grande, com a região inteira) é lida à parte, aos poucos e só na área
            // do projeto; os outros arquivos são o mapa da rede
            List<string> basePaths = paths.Where(PoleBase.IsPoleBase).ToList();
            var files = new List<(string File, List<KmlFeature> Features)>();
            foreach (string path in paths.Except(basePaths))
            {
                // Um arquivo com problema não impede os outros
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
            List<KmlFeature> network = groups.SelectMany(g => g.Features).ToList();
            if (network.Count == 0 && basePaths.Count == 0)
            {
                ed.WriteMessage("\n[AVISO]: Os arquivos não têm pontos nem linhas.");
                return;
            }

            // Zona do desenho; sem ela, a do primeiro elemento do mapa (gravada só na hora de desenhar)
            UtmSettings? projectZone = UtmZone.Get(db);
            UtmSettings? zone = projectZone ?? (network.Count > 0
                ? new UtmSettings { Zone = UtmZone.ZoneFor(network[0].Coords[0].Lon), South = network[0].Coords[0].Lat < 0 }
                : null);
            if (zone == null)
            {
                ed.WriteMessage("\n[AVISO]: Para ler os postes da base, o desenho precisa da Zona UTM do projeto (Configuração de Projeto). " +
                                "Ou escolha junto os arquivos do mapa da rede: a zona vem deles.");
                return;
            }
            UtmSettings utm = zone;
            double center = utm.Zone * 6 - 183;
            int outside = network.SelectMany(f => f.Coords).Count(c => Math.Abs(c.Lon - center) > 4);
            if (outside > 0) ed.WriteMessage($"\n[AVISO]: {outside} coordenada(s) bem fora da zona {utm.Zone}: confira se o mapa é desta região.");

            // Cabos e blocos do plugin que já estão no desenho: os postes "perto dos cabos" e a área a ler da base
            var drawnRoutes = new List<IReadOnlyList<(double X, double Y)>>();
            var drawnPoints = new List<(double X, double Y)>();
            int mapCablesInDrawing = 0;
            bool polesInDrawing = false;
            using (Transaction tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId id in CadHelpers.OpenModelSpace(tr, db, OpenMode.ForRead))
                {
                    DBObject obj = tr.GetObject(id, OpenMode.ForRead);
                    if (obj is Polyline poly && XDataTags.GetCableName(poly) != null)
                    {
                        drawnRoutes.Add(CableDrawing.Path(poly));
                        if (XDataTags.IsFromMap(poly)) mapCablesInDrawing++;
                    }
                    else if (obj is BlockReference br)
                    {
                        bool pole = XDataTags.ReadPole(br) != null;
                        polesInDrawing |= pole;
                        if (pole || XDataTags.ReadBox(br) != null) drawnPoints.Add((br.Position.X, br.Position.Y));
                    }
                }
            }

            if (basePaths.Count > 0)
            {
                (double MinLon, double MinLat, double MaxLon, double MaxLat)? region =
                    BaseRegion(network, drawnRoutes.SelectMany(r => r).Concat(drawnPoints), utm) ?? AskBaseRegion(ed, utm);
                if (region is not { } r) return;
                foreach (string path in basePaths)
                {
                    ed.WriteMessage($"\nLendo a base de postes {Path.GetFileName(path)} (só a região do projeto)...");
                    try
                    {
                        List<KmlFeature> poles = PoleBase.Read(path, r.MinLon, r.MinLat, r.MaxLon, r.MaxLat, out int total);
                        ed.WriteMessage($"\n[INFO]: {poles.Count} de {total} postes da base estão nesta região.");
                        if (poles.Count == 0) continue;
                        var group = new NetworkGroup { Source = Path.GetFileNameWithoutExtension(path), Role = NetworkRole.BasePole };
                        group.Features.AddRange(poles);
                        groups.Add(group);
                    }
                    catch (System.Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException ||
                                                      ex is System.Xml.XmlException)
                    {
                        ed.WriteMessage($"\n[ERRO]: Não foi possível ler {Path.GetFileName(path)} ({ex.Message}).");
                    }
                }
                groups = groups.OrderBy(g => g.Role).ThenBy(g => g.Source, StringComparer.OrdinalIgnoreCase)
                    .ThenByDescending(g => g.Features.Count).ToList();
            }
            List<KmlFeature> all = groups.SelectMany(g => g.Features).ToList();
            if (all.Count == 0)
            {
                ed.WriteMessage("\n[AVISO]: Nada para importar.");
                return;
            }

            var coords = new Dictionary<KmlFeature, List<(double X, double Y)>>();
            foreach (KmlFeature f in all)
            {
                coords[f] = f.Coords.Select(c => UtmZone.FromGeographic(c.Lat, c.Lon, utm.Zone, utm.South)).ToList();
            }

            // Postes da base perto de um cabo (do mapa ou do desenho), para a opção "só perto dos cabos"
            List<IReadOnlyList<(double X, double Y)>> routes = groups.Where(g => g.Role == NetworkRole.Cable).SelectMany(g => g.Features)
                .Select(f => (IReadOnlyList<(double X, double Y)>)coords[f]).Concat(drawnRoutes).ToList();
            var nearCables = new HashSet<KmlFeature>(groups.Where(g => g.Role == NetworkRole.BasePole).SelectMany(g => g.Features)
                .Where(f => NetworkImport.DistanceToRoutes(coords[f][0], routes) <= NetworkImport.NearCable));

            // Tipo dos cabos de cada grupo (sugerido), escolhido na janela
            List<CableModel> catalog = groups.Any(g => g.Role == NetworkRole.Cable) || mapCablesInDrawing > 0
                ? CableProvider.GetCables(ed)
                : new List<CableModel>();
            foreach (NetworkGroup g in groups.Where(g => g.Role == NetworkRole.Cable)) g.Cable = NetworkImport.DefaultCable(g, catalog)?.ShortName;
            if (groups.Any(g => g.Role == NetworkRole.Cable) && catalog.Count == 0)
            {
                foreach (NetworkGroup g in groups.Where(g => g.Role == NetworkRole.Cable)) g.Import = false;
            }

            Func<KmlFeature, bool> takes;
            (double MinX, double MinY, double MaxX, double MaxY)? area;
            bool glue;
            string fileList = paths.Length == 1 ? Path.GetFileName(paths[0]) : $"{paths.Length} arquivos de {Path.GetFileName(Path.GetDirectoryName(paths[0]))}";
            using (var form = new UI.NetworkImportForm(groups, catalog.Select(c => c.ShortName).ToList(), coords, nearCables, fileList,
                       mapCablesInDrawing, polesInDrawing))
            {
                form.PickInDrawing = () => Pick(ed, form);
                if (AcApp.ShowModalDialog(form) != System.Windows.Forms.DialogResult.OK) return;
                area = form.Area;
                takes = form.Takes;
                glue = form.GluePoles;
            }

            // Postes da base de norte para sul (e de oeste para leste): a numeração sai em ordem no mapa
            var chosen = groups.Where(g => g.Import && g.Role != NetworkRole.Pole)
                .Select(g => (Group: g, Features: g.Features.Where(takes)
                    .OrderBy(f => g.Role == NetworkRole.BasePole ? -Math.Round(coords[f][0].Y / 20) : 0)
                    .ThenBy(f => g.Role == NetworkRole.BasePole ? coords[f][0].X : 0).ToList()))
                .Where(x => x.Features.Count > 0).ToList();
            if (chosen.Count == 0) return;

            // Postes da base: modelo (DT ou CC, altura, esforço) e bloco de cada tipo
            var poleData = new Dictionary<KmlFeature, PoleData>();
            foreach (KmlFeature f in chosen.Where(x => x.Group.Role == NetworkRole.BasePole).SelectMany(x => x.Features))
            {
                if (PoleBase.ToPole(f) is PoleData data) poleData[f] = data;
            }
            var poleBlocks = new Dictionary<string, ObjectId>();
            foreach (string type in poleData.Values.Select(d => d.Type).Distinct())
            {
                ObjectId block = InsertPoleCommand.LoadBlock(ed, db, type);
                if (!block.IsNull) poleBlocks[type] = block;
            }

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

            var result = Draw(doc, chosen, coords, catalog, boxBlocks, poleData, poleBlocks, glue, utm, projectZone == null);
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
            public int Pops, Ceos, Ctos, Cables, Icons, BasePoles, WoodPoles;
            public double CableMeters;
            public int SamePlace, SameCable, SamePole, Renumbered, NoBlock, PoleNoBlock, CableByDescription;
            public int Glued, PolesOnCables, Reglued; // Cabos novos ligados a postes, passagens por poste e cabos do desenho religados
            public List<string> MissingFibers = new List<string>(); // "48 fibras (CABO-0076)"
            public int Total => Pops + Ceos + Ctos + Cables + Icons + BasePoles;
        }

        private static ImportResult Draw(Document doc, List<(NetworkGroup Group, List<KmlFeature> Features)> chosen,
            Dictionary<KmlFeature, List<(double X, double Y)>> coords, List<CableModel> catalog,
            Dictionary<string, (ObjectId Id, double Scale, Vector3d Offset)> boxBlocks,
            Dictionary<KmlFeature, PoleData> poleData, Dictionary<string, ObjectId> poleBlocks, bool glue, UtmSettings utm, bool setZone)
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
                var mapCables = new Dictionary<ObjectId, IReadOnlyList<(double X, double Y)>>(); // Cabos do mapa já no desenho
                var marks = new List<(string Layer, Point3d Position)>(); // POP e outros pontos já importados
                foreach (ObjectId id in space)
                {
                    DBObject obj = tr.GetObject(id, OpenMode.ForRead);
                    if (obj is Polyline poly && XDataTags.GetCableName(poly) != null)
                    {
                        IReadOnlyList<(double X, double Y)> path = CableDrawing.Path(poly);
                        routes.Add(path);
                        if (XDataTags.IsFromMap(poly)) mapCables[id] = path;
                    }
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

                // Postes: o desenhado vale (a menos de DrawnPole do poste da base, ou com o mesmo ID Energisa)
                HashSet<int> poleNumbers = Poles.UsedNumbers(tr, space);
                var poleIds = new HashSet<string>(poles.Select(p => p.Data?.EnergisaId ?? "").Where(id => id.Length > 0), StringComparer.OrdinalIgnoreCase);
                bool PoleThere(Point3d p, string id) =>
                    (id.Length > 0 && poleIds.Contains(id)) || poles.Any(q => q.Position.DistanceTo(p) <= NetworkImport.DrawnPole);
                int nextPole = 1;
                // Postes para ligar os cabos: os do desenho e os da base que entram agora (que vêm antes dos cabos)
                List<(double X, double Y)>? polePoints = null;
                List<(double X, double Y)> PolePoints() => polePoints ??= poles.Select(p => (p.Position.X, p.Position.Y)).ToList();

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

                            case NetworkRole.BasePole:
                                if (!poleData.TryGetValue(f, out PoleData? pole)) break;
                                if (!poleBlocks.TryGetValue(pole.Type, out ObjectId poleBlock)) { result.PoleNoBlock++; break; }
                                if (PoleThere(point, pole.EnergisaId)) { result.SamePole++; break; }
                                nextPole = Poles.NextFree(poleNumbers, nextPole);
                                pole.Number = nextPole;
                                poleNumbers.Add(nextPole);
                                BlockReference placed = InsertPoleCommand.PlacePole(tr, db, space, poleBlock, point, 0, pole, utm);
                                // Entra na lista: as caixas que vêm depois se ligam a ele, e não entra outro em cima
                                poles.Add(new PoleInfo { Id = placed.ObjectId, Position = point, Number = PoleData.NumberText(pole.Number), Data = pole });
                                if (pole.EnergisaId.Length > 0) poleIds.Add(pole.EnergisaId);
                                result.BasePoles++;
                                if (pole.EffortDaN <= 0) result.WoodPoles++;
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
                                // Ligado aos postes: passa pelos postes perto da linha do mapa (sem nenhum perto, fica o traçado)
                                int onPoles = 0;
                                List<(double X, double Y)> route = glue ? NetworkImport.RouteThroughPoles(xy, PolePoints(), out onPoles) : xy;
                                // Já no desenho: o mesmo traçado do mapa, ou o mesmo percurso pelos postes
                                if (routes.Any(r =>
                                    {
                                        List<(double X, double Y)> drawn = r.ToList();
                                        return NetworkImport.SameRoute(drawn, xy) || NetworkImport.SameRoute(drawn, route);
                                    }))
                                {
                                    result.SameCable++;
                                    break;
                                }
                                CableModel? cable = NetworkImport.CableFor(f, group, catalog, out bool byDescription);
                                if (cable == null) break;
                                if (byDescription) result.CableByDescription++;
                                else if ((NetworkImport.FibersIn(f.Description) ?? NetworkImport.FibersIn(f.Name)) is int fibers)
                                    result.MissingFibers.Add($"{fibers} fibras ({(f.Name.Length > 0 ? f.Name : "sem nome")})");
                                if (onPoles > 0)
                                {
                                    result.CableMeters += DrawGlued(tr, db, space, route, cable, group.Backbone);
                                    result.Glued++;
                                    result.PolesOnCables += onPoles;
                                    routes.Add(route);
                                }
                                else
                                {
                                    result.CableMeters += DrawCable(tr, db, space, xy, cable, group.Backbone);
                                    routes.Add(xy);
                                }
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

                // Cabos do mapa que já estavam no desenho (de uma importação anterior): passam pelos postes que existem agora.
                // Só os que vieram do mapa: os lançados à mão nunca mudam.
                if (glue)
                {
                    foreach (KeyValuePair<ObjectId, IReadOnlyList<(double X, double Y)>> entry in mapCables)
                    {
                        ObjectId id = entry.Key;
                        IReadOnlyList<(double X, double Y)> path = entry.Value;
                        List<(double X, double Y)> route = NetworkImport.RouteThroughPoles(path, PolePoints(), out int on);
                        if (on == 0 || NetworkImport.SameRoute(path.ToList(), route) || CadHelpers.IsOnLockedLayer(tr, id)) continue;
                        var old = (Polyline)tr.GetObject(id, OpenMode.ForRead);
                        string name = XDataTags.GetCableName(old) ?? "";
                        CableModel cable = CableProvider.Find(catalog, name) ?? new CableModel { ShortName = name, FullName = name };
                        bool backbone = XDataTags.IsBackbone(old);
                        EraseCableTexts(tr, space, old, path, name, routes.Where(r => !ReferenceEquals(r, path)).ToList());
                        old.UpgradeOpen();
                        old.Erase();
                        DrawGlued(tr, db, space, route, cable, backbone); // Cabo que já existia: não entra na metragem importada
                        routes.Remove(path);
                        routes.Add(route);
                        result.Reglued++;
                        result.PolesOnCables += on;
                    }
                }
                tr.Commit();
            }
            return result;
        }

        /// <summary>Cabo do plugin passando pelos postes (vão a vão, como o Lançar Cabo), marcado como vindo do mapa.</summary>
        private static double DrawGlued(Transaction tr, Database db, BlockTableRecord space, List<(double X, double Y)> route,
            CableModel cable, bool backbone)
        {
            List<Point3d> vertices = route.Select(p => new Point3d(p.X, p.Y, 0)).ToList();
            Polyline poly = CableDrawing.Draw(tr, db, space, vertices, CableDrawing.SpanLengths(vertices), cable, backbone);
            XDataTags.TagCable(tr, db, poly, cable.ShortName, backbone, fromMap: true);
            return poly.Length;
        }

        /// <summary>
        /// Apaga os textos do cabo (nome e metragens, na layer dele), achados como no Trocar Cabo: perto dele e mais perto
        /// dele que de qualquer outro cabo.
        /// </summary>
        private static void EraseCableTexts(Transaction tr, BlockTableRecord space, Polyline poly, IReadOnlyList<(double X, double Y)> path,
            string name, IList<IReadOnlyList<(double X, double Y)>> others)
        {
            var texts = new List<ObjectId>();
            foreach (ObjectId id in space)
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity ent || !ent.Layer.Equals(poly.Layer, StringComparison.OrdinalIgnoreCase)) continue;
                string? content = ent is MText m ? m.Text : ent is DBText t ? t.TextString : null;
                if (content == null || CableSwap.Classify(content, name) == CableTextKind.None) continue;
                double height = ent is MText mt ? mt.TextHeight : ((DBText)ent).Height;
                Extents3d box;
                try { box = ent.GeometricExtents; }
                catch (Autodesk.AutoCAD.Runtime.Exception) { continue; } // Texto vazio
                var center = ((box.MinPoint.X + box.MaxPoint.X) / 2, (box.MinPoint.Y + box.MaxPoint.Y) / 2);
                if (CableSwap.Belongs(center, path, others, 4 * height)) texts.Add(id);
            }
            foreach (ObjectId id in texts) tr.GetObject(id, OpenMode.ForWrite).Erase();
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
            XDataTags.TagCable(tr, db, poly, cable.ShortName, backbone, fromMap: true); // Pode ser ligado aos postes depois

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
            if (r.BasePoles > 0) parts.Add($"{r.BasePoles} poste(s) da base" + (r.WoodPoles > 0 ? $" ({r.WoodPoles} de madeira, sem esforço)" : ""));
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
            if (r.PoleNoBlock > 0) ed.WriteMessage($"\n[AVISO]: {r.PoleNoBlock} poste(s) da base ficaram de fora: falta o bloco do tipo no BLOCOS.dwg.");
            if (r.SamePole > 0)
                ed.WriteMessage($"\n[INFO]: {r.SamePole} poste(s) da base não entraram: já há um poste desenhado a até {NetworkImport.DrawnPole:0} m " +
                                "(vale o desenhado) ou com o mesmo ID Energisa.");
            if (r.BasePoles > 0)
                ed.WriteMessage("\n[DICA]: Os postes da base entram com o modelo e o ID da Energisa, numerados de norte para sul; o Numerar Auto " +
                                "refaz a numeração seguindo os cabos. DT entra com rotação 0°.");
            int survey = groups.Where(g => g.Role == NetworkRole.Pole).Sum(g => g.Features.Count);
            if (survey > 0) ed.WriteMessage($"\n[INFO]: {survey} poste(s) do levantamento ficaram de fora: os postes vêm da base da Energisa.");
            if (r.Glued > 0 || r.Reglued > 0)
                ed.WriteMessage($"\n[INFO]: Ligados aos postes: {r.Glued} cabo(s) novo(s)" +
                                (r.Reglued > 0 ? $" e {r.Reglued} cabo(s) do mapa que já estavam no desenho" : "") +
                                $", passando {r.PolesOnCables} vez(es) por poste. Esquina sem poste perto ficou como vértice: o Esforço no " +
                                "Percurso marca SEM POSTE ali.");
            if (r.Cables - r.Glued > 0)
                ed.WriteMessage($"\n[INFO]: {r.Cables - r.Glued} cabo(s) seguem o traçado do mapa (sem poste perto ou sem a opção ligados aos " +
                                "postes): a metragem é a total do cabo. Quando entrarem postes ali, rode o Importar Rede de novo com " +
                                "\"Ligados aos postes\" que eles passam pelos postes.");
        }

        private const double BaseMargin = 0.003; // graus (cerca de 330 m) em volta da rede, na leitura da base de postes

        /// <summary>
        /// Região a ler da base de postes, em graus: a do mapa da rede e do que o plugin já desenhou, com folga. Null se não
        /// houver nenhum dos dois.
        /// </summary>
        private static (double MinLon, double MinLat, double MaxLon, double MaxLat)? BaseRegion(List<KmlFeature> network,
            IEnumerable<(double X, double Y)> drawn, UtmSettings utm)
        {
            var points = network.SelectMany(f => f.Coords).ToList();
            foreach (var (x, y) in drawn)
            {
                var (lat, lon) = UtmZone.ToGeographic(x, y, utm.Zone, utm.South);
                points.Add((lon, lat));
            }
            if (points.Count == 0) return null;
            return (points.Min(p => p.Lon) - BaseMargin, points.Min(p => p.Lat) - BaseMargin,
                    points.Max(p => p.Lon) + BaseMargin, points.Max(p => p.Lat) + BaseMargin);
        }

        /// <summary>Sem mapa da rede nem nada desenhado: o usuário marca no desenho a área dos postes. Null se cancelar.</summary>
        private static (double MinLon, double MinLat, double MaxLon, double MaxLat)? AskBaseRegion(Editor ed, UtmSettings utm)
        {
            ed.WriteMessage("\nA base tem os postes de uma região inteira: marque a área do projeto (com o mapa de fundo ou as ruas).");
            PromptPointResult first = ed.GetPoint("\nPrimeiro canto da área dos postes: ");
            if (first.Status != PromptStatus.OK) return null;
            PromptPointResult second = ed.GetCorner("\nCanto oposto: ", first.Value);
            if (second.Status != PromptStatus.OK) return null;
            Matrix3d ucs = ed.CurrentUserCoordinateSystem;
            Point3d a = first.Value.TransformBy(ucs), b = second.Value.TransformBy(ucs);
            var (lat1, lon1) = UtmZone.ToGeographic(a.X, a.Y, utm.Zone, utm.South);
            var (lat2, lon2) = UtmZone.ToGeographic(b.X, b.Y, utm.Zone, utm.South);
            return (Math.Min(lon1, lon2), Math.Min(lat1, lat2), Math.Max(lon1, lon2), Math.Max(lat1, lat2));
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
