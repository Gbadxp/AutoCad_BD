using FiberPlugin.Core;
using static FiberPlugin.UI.FormLayout;

namespace FiberPlugin.UI
{
    /// <summary>
    /// Janela do Importar Rede: os grupos achados nos arquivos (POP, postes da base da Energisa, CEO, CTO, cabos por
    /// arquivo e cor), para marcar o que entra, escolher o tipo dos cabos de cada grupo e se é backbone, a parte (tudo ou
    /// uma área marcada no desenho) e se os postes da base entram todos ou só os perto dos cabos. Os postes do
    /// levantamento de campo ficam de fora: os postes vêm da base.
    /// </summary>
    internal class NetworkImportForm : ThemedForm
    {
        private const int ColImport = 0, ColGroup = 1, ColCount = 2, ColRole = 3, ColCable = 4, ColBackbone = 5;
        private const int RowHeight = 36;

        private readonly List<NetworkGroup> _groups;
        private readonly IReadOnlyDictionary<KmlFeature, List<(double X, double Y)>> _coords;
        private readonly HashSet<KmlFeature> _basePoles;
        private readonly ISet<KmlFeature> _nearCables;
        private readonly ThemedGrid _grid;
        private readonly ChoiceBar _scope;
        private readonly ChoiceBar? _poleScope;
        private readonly ChoiceBar? _route;
        private readonly int _mapCablesInDrawing;
        private readonly ThemedButton _pick;
        private readonly StatusLabel _status;
        private readonly ThemedButton _ok;
        private bool _onlyNearCables, _glue;

        /// <summary>Os postes da base entram só se estiverem a até NetworkImport.NearCable de um cabo.</summary>
        public bool OnlyNearCables => _onlyNearCables;

        /// <summary>Os cabos do mapa (os novos e os que já estão no desenho) passam pelos postes.</summary>
        public bool GluePoles => _glue;

        /// <summary>Marca a área no desenho (dois cantos, em coordenadas do desenho); null se o usuário cancelar.</summary>
        public Func<(double X1, double Y1, double X2, double Y2)?>? PickInDrawing { get; set; }

        /// <summary>Área da parte a importar (null = tudo).</summary>
        public (double MinX, double MinY, double MaxX, double MaxY)? Area { get; private set; }

        /// <param name="groups">Grupos achados nos arquivos; a janela grava neles o que o usuário escolher.</param>
        /// <param name="cables">Nomes curtos dos cabos do catálogo.</param>
        /// <param name="coords">Coordenadas de cada elemento no desenho (UTM), para contar o que cai na área.</param>
        /// <param name="nearCables">Postes da base a até NetworkImport.NearCable de um cabo (do mapa ou do desenho).</param>
        /// <param name="mapCablesInDrawing">Cabos do mapa já no desenho (de uma importação anterior), que também podem ser ligados.</param>
        /// <param name="polesInDrawing">O desenho já tem postes.</param>
        public NetworkImportForm(List<NetworkGroup> groups, IList<string> cables,
            IReadOnlyDictionary<KmlFeature, List<(double X, double Y)>> coords, ISet<KmlFeature> nearCables, string files,
            int mapCablesInDrawing = 0, bool polesInDrawing = false)
        {
            _groups = groups;
            _coords = coords;
            _nearCables = nearCables;
            _mapCablesInDrawing = mapCablesInDrawing;
            _basePoles = new HashSet<KmlFeature>(groups.Where(g => g.Role == NetworkRole.BasePole).SelectMany(g => g.Features));

            Text = "Fiber Plugin - Importar Rede";
            ClientSize = new Size(820, 640);
            MinimumSize = new Size(700, 520);

            var header = new HeaderPanel
            {
                IconCommand = "FIBRA_IMPORTAR_REDE",
                Title = "Importar Rede",
                Subtitle = "POP, postes da base Energisa, caixas e cabos do mapa da rede (KMZ/KML), por partes"
            };

            // ---------- Grupos ----------
            _grid = new ThemedGrid { EditMode = DataGridViewEditMode.EditOnEnter };
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Entra", FillWeight = 8, FlatStyle = FlatStyle.Flat });
            _grid.AddText("Grupo (arquivo · cor)", 42).ReadOnly = true;
            _grid.AddText("Qtd", 8, numeric: true).ReadOnly = true;
            _grid.AddText("Vira", 16).ReadOnly = true;
            _grid.AddCombo("Cabo", 22, cables);
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Backbone", FillWeight = 11, FlatStyle = FlatStyle.Flat });
            foreach (NetworkGroup g in groups)
            {
                int index = _grid.Rows.Add(g.Import, g.Label, g.Features.Count, NetworkImport.RoleName(g.Role),
                    g.Role == NetworkRole.Cable ? g.Cable : null, g.Backbone);
                DataGridViewRow row = _grid.Rows[index];
                if (g.Role != NetworkRole.Cable)
                {
                    // Sem cabo e sem backbone: células vazias, só leitura
                    row.Cells[ColCable] = new DataGridViewTextBoxCell { Value = "" };
                    row.Cells[ColBackbone] = new DataGridViewTextBoxCell { Value = "" };
                    row.Cells[ColCable].ReadOnly = row.Cells[ColBackbone].ReadOnly = true;
                }
                if (g.Role == NetworkRole.Pole)
                {
                    row.Cells[ColImport].ReadOnly = true;
                    row.DefaultCellStyle.ForeColor = Theme.Muted;
                }
            }
            // A caixa de marcar grava na hora (para o resumo embaixo acompanhar)
            _grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_grid.CurrentCell is DataGridViewCheckBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _grid.CellValueChanged += (s, e) => UpdateStatus();
            Label gridHint = Hint("Marque o que entra. Cabo: o tipo dos cabos do grupo que não dizem as fibras na descrição (\"CABO DE 24\" " +
                                  "entra como o cabo de 24 fibras do catálogo). Os postes vêm da base da Energisa (modelo e ID dela).");

            // ---------- Parte ----------
            _scope = new ChoiceBar("Tudo", "Só uma área");
            _pick = new ThemedButton("Marcar no desenho", false) { Margin = new Padding(8, 3, 0, 3) };
            var scopeRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty, BackColor = Theme.Background };
            scopeRow.Controls.AddRange(new Control[] { _scope, _pick });
            var options = new List<(string, Control)> { ("Importar", scopeRow) };
            if (_basePoles.Count > 0)
            {
                // Postes da base: os da rua toda ou só os do caminho dos cabos (do mapa e do desenho)
                _poleScope = new ChoiceBar("Todos na área", $"Só perto dos cabos (até {NetworkImport.NearCable:0} m)");
                options.Add(("Postes da base", _poleScope));
            }
            if (groups.Any(g => g.Role == NetworkRole.Cable) || mapCablesInDrawing > 0)
            {
                // Cabo pelo traçado do mapa (esquina a esquina) ou passando pelos postes (vão a vão, com esforço)
                _route = new ChoiceBar("Pelo traçado do mapa", $"Ligados aos postes (até {NetworkImport.GlueTolerance:0} m)");
                options.Add(("Cabos", _route));
            }
            TableLayoutPanel scope = OptionGrid(130, RowHeight, options.ToArray());
            Label scopeHint = Hint("O que já está no desenho (CTO/CEO/POP no mesmo lugar, o mesmo cabo) não entra de novo, e o poste da base " +
                                   $"a até {NetworkImport.DrawnPole:0} m de um poste desenhado também não: vale o desenhado. Ligados aos postes: " +
                                   "o cabo passa pelos postes perto da linha do mapa (esquina sem poste fica como vértice)" +
                                   (mapCablesInDrawing > 0 ? $", e os {mapCablesInDrawing} cabo(s) do mapa que já estão no desenho também." : "."));
            _status = new StatusLabel();

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18, 4, 18, 8), BackColor = Theme.Background };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var (control, height) in new (Control, float)[]
            {
                (new SectionLabel("O que tem nos arquivos"), 28), (_grid, 0), (gridHint, 40),
                (new SectionLabel("Parte"), 30), (scope, RowHeight * options.Count), (scopeHint, 40), (_status, 30)
            })
            {
                body.RowStyles.Add(height > 0 ? new RowStyle(SizeType.Absolute, height) : new RowStyle(SizeType.Percent, 100));
                control.Dock = DockStyle.Fill;
                body.Controls.Add(control, 0, body.RowCount++);
            }

            var footer = new FooterPanel { Hint = files };
            _ok = new ThemedButton("Importar", true);
            var cancel = new ThemedButton("Cancelar", false) { DialogResult = DialogResult.Cancel };
            footer.AddButton(_ok);
            footer.AddButton(cancel);

            Controls.Add(body);
            Controls.Add(header);
            Controls.Add(footer);
            AcceptButton = _ok;
            CancelButton = cancel;

            _scope.SelectedIndex = 0;
            _scope.SelectedChanged += (s, e) => UpdateStatus();
            if (_poleScope != null)
            {
                _poleScope.SelectedIndex = _nearCables.Count > 0 ? 1 : 0;
                _poleScope.SelectedChanged += (s, e) => UpdateStatus();
            }
            if (_route != null)
            {
                // Com postes (da base ou do desenho), os cabos já entram ligados a eles
                _route.SelectedIndex = _basePoles.Count > 0 || polesInDrawing ? 1 : 0;
                _route.SelectedChanged += (s, e) => UpdateStatus();
            }
            _pick.Click += (s, e) => Pick();
            _ok.Click += (s, e) =>
            {
                _grid.EndEdit();
                if (Summary(out _) == null) return;
                Save();
                DialogResult = DialogResult.OK;
                Close();
            };
            Shown += (s, e) => _pick.Visible = PickInDrawing != null;
            UpdateStatus();
        }

        private void Pick()
        {
            if (PickInDrawing?.Invoke() is not { } p) return;
            if (Math.Abs(p.X2 - p.X1) < 1 || Math.Abs(p.Y2 - p.Y1) < 1)
            {
                _status.Set("A área marcada é pequena demais: clique dois cantos opostos.", StatusKind.Error);
                return;
            }
            Area = (Math.Min(p.X1, p.X2), Math.Min(p.Y1, p.Y2), Math.Max(p.X1, p.X2), Math.Max(p.Y1, p.Y2));
            _scope.SelectedIndex = 1;
            UpdateStatus();
        }

        /// <summary>Grava nos grupos o que foi escolhido na tabela; sem área escolhida, importa tudo.</summary>
        private void Save()
        {
            for (int i = 0; i < _groups.Count; i++)
            {
                NetworkGroup g = _groups[i];
                DataGridViewRow row = _grid.Rows[i];
                g.Import = g.Role != NetworkRole.Pole && row.Cells[ColImport].Value is true;
                if (g.Role != NetworkRole.Cable) continue;
                g.Cable = _grid.CellText(i, ColCable);
                g.Backbone = row.Cells[ColBackbone].Value is true;
            }
            if (_scope.SelectedIndex == 0) Area = null;
            _onlyNearCables = _poleScope?.SelectedIndex == 1;
            _glue = _route?.SelectedIndex == 1;
        }

        /// <summary>
        /// O elemento entra: cai na área escolhida (sem área, todos) e, nos postes da base com "só perto dos cabos", está perto
        /// de um cabo. Vale depois de a janela fechar: não lê os controles.
        /// </summary>
        public bool Takes(KmlFeature feature) =>
            (Area is not { } a || Touches(feature, a)) && (!_onlyNearCables || !_basePoles.Contains(feature) || _nearCables.Contains(feature));

        /// <summary>Enquanto a janela está aberta: pela escolha atual (Tudo ou a área marcada; postes todos ou perto dos cabos).</summary>
        private bool InScope(KmlFeature feature) =>
            (_scope.SelectedIndex == 0 || Area is not { } a || Touches(feature, a)) &&
            (_poleScope?.SelectedIndex != 1 || !_basePoles.Contains(feature) || _nearCables.Contains(feature));

        private bool Touches(KmlFeature feature, (double MinX, double MinY, double MaxX, double MaxY) a) =>
            _coords.TryGetValue(feature, out List<(double X, double Y)>? points) &&
            NetworkImport.Touches(points, a.MinX, a.MinY, a.MaxX, a.MaxY);

        private void UpdateStatus()
        {
            string? summary = Summary(out string? error);
            if (error != null) _status.Set(error, StatusKind.Error);
            else if (summary != null) _status.Set(summary, StatusKind.Ok);
            _ok.Enabled = summary != null;
        }

        /// <summary>"Vão entrar: 1 POP, 6 CEO, 264 CTO e 81 cabos"; null (e o motivo) se ainda não dá para importar.</summary>
        private string? Summary(out string? error)
        {
            error = null;
            if (_scope.SelectedIndex == 1 && Area == null)
            {
                error = "Clique em \"Marcar no desenho\" e marque os dois cantos da parte a importar.";
                return null;
            }
            var counts = new Dictionary<NetworkRole, int>();
            for (int i = 0; i < _groups.Count; i++)
            {
                NetworkGroup g = _groups[i];
                if (g.Role == NetworkRole.Pole || _grid.Rows[i].Cells[ColImport].Value is not true) continue;
                if (g.Role == NetworkRole.Cable && _grid.CellText(i, ColCable).Length == 0)
                {
                    error = $"Escolha o cabo de \"{g.Label}\".";
                    return null;
                }
                int n = g.Features.Count(InScope);
                if (n > 0) counts[g.Role] = (counts.TryGetValue(g.Role, out int c) ? c : 0) + n;
            }
            if (counts.Count == 0)
            {
                error = _scope.SelectedIndex == 1 ? "Nada do que está marcado cai nessa área." : "Marque pelo menos um grupo.";
                return null;
            }
            var parts = counts.OrderBy(c => c.Key).Select(c => c.Key switch
            {
                NetworkRole.BasePole => $"{c.Value} poste(s) da base",
                NetworkRole.Cable => $"{c.Value} cabo(s)",
                NetworkRole.Other => $"{c.Value} ícone(s)",
                _ => $"{c.Value} {NetworkImport.RoleName(c.Key)}"
            }).ToList();
            string list = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " e " + parts.Last();
            return (_scope.SelectedIndex == 1 ? "Na área marcada, vão entrar: " : "Vão entrar: ") + list + ".";
        }
    }
}
