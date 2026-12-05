using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace FiberPlugin.Core
{
    /// <summary>
    /// Identifica as entidades do plugin via XData, em vez de deduzir tudo pelo nome da layer.
    /// Formato: [RegApp FIBRA_PLUGIN] [1000 tipo] [dados...]
    /// </summary>
    public static class XDataTags
    {
        private const string CableKind = "CABO";
        private const string EffortKind = "ESFORCO";
        private const string SheetIndexKind = "FOLHA";
        private const string PoleKind = "POSTE";
        private const string PoleLabelKind = "ROTULO_POSTE";
        private const string BoxKind = "CAIXA";
        private const string CheckKind = "VERIFICACAO";
        private const string MapKind = "MAPA";
        private const string ReserveKind = "RESERVA";
        private const string StrandKind = "CORDOALHA";

        private static TypedValue Text(string value) => new TypedValue((int)DxfCode.ExtendedDataAsciiString, value);
        private static TypedValue Int(int value) => new TypedValue((int)DxfCode.ExtendedDataInteger32, value);
        private static TypedValue Real(double value) => new TypedValue((int)DxfCode.ExtendedDataReal, value);

        /// <summary>Grava na CTO/CEO o tipo, o número, o poste vinculado e os splitters (desde a 1.9.102).</summary>
        public static void TagBox(Transaction tr, Database db, Entity ent, BoxData data)
        {
            if (data.Splitters.Count > 0)
                Write(tr, db, ent, BoxKind, Text(data.Kind), Int(data.Number), Text(data.PoleHandle), Text(data.SplittersCode));
            else
                Write(tr, db, ent, BoxKind, Text(data.Kind), Int(data.Number), Text(data.PoleHandle));
        }

        public static BoxData? ReadBox(Entity ent)
        {
            TypedValue[]? d = Read(ent, BoxKind, 3);
            if (d == null || d[0].Value is not string kind || d[1].Value is not int number) return null;
            return new BoxData
            {
                Kind = kind, Number = number, PoleHandle = d[2].Value as string ?? "",
                Splitters = BoxData.ParseSplitters(d.Length > 3 ? d[3].Value as string : null)
            };
        }

        /// <summary>Grava no bloco os dados do poste: número, tipo (DT/CC), altura, esforço nominal e esforço existente.</summary>
        public static void TagPole(Transaction tr, Database db, Entity ent, PoleData data)
        {
            // O material (1.9.110) só vai quando existe: os postes de sempre ficam gravados igual às versões anteriores
            if (data.Material.Length > 0)
                Write(tr, db, ent, PoleKind, Int(data.Number), Text(data.Type), Real(data.HeightM), Real(data.EffortDaN), Real(data.ExistingKgf),
                    Text(data.EnergisaId), Text(data.Material));
            else
                Write(tr, db, ent, PoleKind, Int(data.Number), Text(data.Type), Real(data.HeightM), Real(data.EffortDaN), Real(data.ExistingKgf),
                    Text(data.EnergisaId));
        }

        public static PoleData? ReadPole(Entity ent)
        {
            TypedValue[]? d = Read(ent, PoleKind, 4);
            if (d == null || d[0].Value is not int number || d[1].Value is not string type ||
                d[2].Value is not double height || d[3].Value is not double effort) return null;

            // Esforço existente e ID da Energisa vieram depois (1.9.15): postes antigos não têm
            return new PoleData
            {
                Number = number,
                Type = type,
                HeightM = height,
                EffortDaN = effort,
                ExistingKgf = d.Length > 4 && d[4].Value is double existing ? existing : 0,
                EnergisaId = d.Length > 5 ? d[5].Value as string ?? "" : "",
                Material = d.Length > 6 ? d[6].Value as string ?? "" : ""
            };
        }

        /// <summary>
        /// Marca o texto de identificação com o handle do bloco (poste, CTO ou CEO) a que ele pertence, como texto (1000).
        /// As versões 1.9.47 e 1.9.48 gravavam como handle do AutoCAD (1005); voltou a ser texto por precaução, porque a
        /// numeração deixou de andar nessas versões e o 1005 nunca foi testado no AutoCAD (não está confirmado que era ele).
        /// A leitura aceita os dois. A cópia do texto não acompanha o handle: quem acha o texto certo em desenho copiado é
        /// o LabelMatching.
        /// </summary>
        public static void TagPoleLabel(Transaction tr, Database db, Entity ent, string ownerHandle) =>
            Write(tr, db, ent, PoleLabelKind, Text(ownerHandle));

        /// <summary>Handle do bloco dono do texto (dos dois jeitos de gravar). Null se não for texto de identificação.</summary>
        public static string? GetPoleLabelOwner(Entity ent) => GetPoleLabelOwner(ent, out _);

        /// <param name="isHandle">True se gravado como handle do AutoCAD (1.9.47 e 1.9.48), que o COPY e o colar mantêm certo.</param>
        public static string? GetPoleLabelOwner(Entity ent, out bool isHandle)
        {
            TypedValue[]? d = Read(ent, PoleLabelKind, 1);
            isHandle = d != null && d[0].TypeCode == (short)DxfCode.ExtendedDataHandle;
            string? owner = d?[0].Value?.ToString();
            if (owner == "0") { owner = ""; isHandle = false; } // O AUDIT zera handle que não existe mais
            return owner;
        }

        /// <summary>Marca o retângulo/nome de uma folha no quadro de articulação (Model), com o prefixo das folhas.</summary>
        public static void TagSheetIndex(Transaction tr, Database db, Entity ent, string prefix) =>
            Write(tr, db, ent, SheetIndexKind, Text(prefix));

        public static string? GetSheetIndexPrefix(Entity ent) => Read(ent, SheetIndexKind, 1)?[0].Value as string;

        /// <summary>Marca o círculo/texto de uma não conformidade do Verificar Projeto (apagados a cada verificação).</summary>
        public static void TagCheck(Transaction tr, Database db, Entity ent) => Write(tr, db, ent, CheckKind);

        public static bool IsCheck(Entity ent) => Read(ent, CheckKind, 0) != null;

        /// <summary>Marca a imagem do mapa de fundo (e o crédito dela) do Importar Ruas: trocadas ao pedir o mapa de novo.</summary>
        public static void TagMap(Transaction tr, Database db, Entity ent) => Write(tr, db, ent, MapKind);

        public static bool IsMap(Entity ent) => Read(ent, MapKind, 0) != null;

        /// <summary>Marca a seta e o texto da reserva técnica com a metragem dela.</summary>
        public static void TagReserve(Transaction tr, Database db, Entity ent, double meters) =>
            Write(tr, db, ent, ReserveKind, Real(meters));

        public static bool IsReserve(Entity ent) => Read(ent, ReserveKind, 0) != null;

        /// <summary>Marca a linha da cordoalha e os textos de metragem dela.</summary>
        public static void TagStrand(Transaction tr, Database db, Entity ent) => Write(tr, db, ent, StrandKind);

        public static bool IsStrand(Entity ent) => Read(ent, StrandKind, 0) != null;

        /// <summary>Marca a polilinha como cabo do tipo informado (nome curto do catálogo).</summary>
        /// <param name="fromMap">Cabo que veio do mapa no Importar Rede: pode ser ligado aos postes de novo quando entrarem
        /// mais postes. Os cabos lançados à mão nunca têm essa marca.</param>
        public static void TagCable(Transaction tr, Database db, Entity ent, string cableShortName, bool backbone = false, bool fromMap = false)
        {
            var values = new List<TypedValue> { Text(cableShortName) };
            if (backbone) values.Add(Text(BackboneMark));
            if (fromMap) values.Add(Text(MapRouteMark));
            Write(tr, db, ent, CableKind, values.ToArray());
        }

        private const string BackboneMark = "BACKBONE";
        private const string MapRouteMark = "DO_MAPA";

        /// <summary>O cabo veio do mapa no Importar Rede (e ninguém trocou o tipo dele depois).</summary>
        public static bool IsFromMap(Entity ent) => Read(ent, CableKind, 2)?.Skip(1).Any(v => v.Value as string == MapRouteMark) == true;

        /// <summary>O cabo foi lançado como backbone (cabo tronco, Lançar Backbone).</summary>
        public static bool IsBackbone(Entity ent) =>
            Read(ent, CableKind, 2)?[1].Value as string == BackboneMark ||
            ent.Layer.StartsWith(FiberSettings.BackboneLayerPrefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Marca a seta/texto de esforço com os dados do cálculo (lidos pelo relatório). O ponto vai duas vezes: o do
        /// cálculo (1010, fica como foi gravado) e o que acompanha a entidade no COPY, MOVE e colar (1011, desde a 1.9.53).
        /// </summary>
        public static void TagEffortMarker(Transaction tr, Database db, Entity ent, EffortMarkerData data) =>
            Write(tr, db, ent, EffortKind,
                new TypedValue((int)DxfCode.ExtendedDataXCoordinate, data.Point),
                Real(data.Kgf), Real(data.AngleDeg), Text(data.Situation), Text(data.PoleHandle), Int(data.CableCount),
                Real(data.TopKgf ?? -1),
                new TypedValue((int)DxfCode.ExtendedDataWorldXCoordinate, data.Point),
                Int(data.NoPole ? 1 : 0)); // Aviso de ponto sem poste no lugar da seta (desde a 1.9.61)

        /// <summary>Dados completos da seta de esforço. Null em setas de versões antigas (só com o ponto).</summary>
        public static EffortMarkerData? ReadEffortMarker(Entity ent)
        {
            TypedValue[]? d = Read(ent, EffortKind, 6);
            if (d == null || d[0].Value is not Point3d point || d[1].Value is not double kgf || d[2].Value is not double angle ||
                d[5].Value is not int cables) return null;

            return new EffortMarkerData
            {
                Point = point,
                Kgf = kgf,
                AngleDeg = angle,
                Situation = d[3].Value as string ?? "",
                PoleHandle = d[4].Value as string ?? "",
                CableCount = cables,
                TopKgf = d.Length > 6 && d[6].Value is double top && top >= 0 ? top : (double?)null,
                Current = CurrentEffortPoint(ent, d),
                NoPole = d.Length > 8 && d[8].Value is int noPole && noPole == 1
            };
        }

        /// <summary>
        /// Ponto do poste de qualquer seta de esforço (também as de versões antigas), onde a seta está hoje quando dá para
        /// saber (bloco da seta ou ponto 1011): a seta copiada ou movida leva o ponto 1010 do lugar original.
        /// </summary>
        public static bool TryGetEffortPole(Entity ent, out Point3d pole)
        {
            TypedValue[]? d = Read(ent, EffortKind, 1);
            object? value = d?[0].Value;
            pole = d != null && CurrentEffortPoint(ent, d) is Point3d current ? current : value is Point3d p ? p : Point3d.Origin;
            return value is Point3d;
        }

        /// <summary>
        /// Onde a seta está hoje: o ponto 1011, gravado no ponto do cálculo e que anda junto com a seta (copiada, movida,
        /// ou mais para a ponta para o texto não encostar em nada). Nas setas de antes dele, o ponto de inserção do bloco
        /// (inserido no ponto do cálculo); null nas desenhadas sem bloco por versões anteriores à 1.9.53.
        /// </summary>
        private static Point3d? CurrentEffortPoint(Entity ent, TypedValue[] d)
        {
            if (d.Length > 7 && d[7].Value is Point3d world) return world;
            return ent is BlockReference br ? br.Position : (Point3d?)null;
        }

        /// <summary>
        /// Nome curto do cabo desta entidade. Lê o XData; para desenhos feitos com versões
        /// anteriores do plugin, cai no nome da layer (FIBRA_CABO_ASU-80_06F.O → ASU-80 06F.O).
        /// </summary>
        public static string? GetCableName(Entity ent)
        {
            if (Read(ent, CableKind, 1)?[0].Value is string name) return name;

            foreach (string prefix in new[] { FiberSettings.CableLayerPrefix, FiberSettings.BackboneLayerPrefix })
            {
                if (ent.Layer.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return ent.Layer.Substring(prefix.Length).Replace("_", " ");
            }
            return null;
        }

        private static void Write(Transaction tr, Database db, Entity ent, string kind, params TypedValue[] data)
        {
            CadHelpers.EnsureRegApp(tr, db);
            var values = new TypedValue[data.Length + 2];
            values[0] = new TypedValue((int)DxfCode.ExtendedDataRegAppName, FiberSettings.AppName);
            values[1] = Text(kind);
            data.CopyTo(values, 2);
            using (var buffer = new ResultBuffer(values)) ent.XData = buffer; // A entidade fica com uma cópia
        }

        /// <summary>Dados depois do tipo, se a entidade for do tipo pedido e tiver pelo menos <paramref name="count"/> valores.</summary>
        private static TypedValue[]? Read(Entity ent, string kind, int count)
        {
            using (ResultBuffer? rb = ent.GetXDataForApplication(FiberSettings.AppName))
            {
                TypedValue[]? d = rb?.AsArray();
                if (d == null || d.Length < count + 2 || (d[1].Value as string) != kind) return null;

                var data = new TypedValue[d.Length - 2];
                Array.Copy(d, 2, data, 0, data.Length);
                return data;
            }
        }
    }
}
