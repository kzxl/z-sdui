using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Forms;
using Sdui.Contracts;

namespace SduiPoC.WinForms
{
    /// <summary>
    /// Desktop Renderer "native WinForms" cho UI Definition.
    /// Trong PoC này dùng control chuẩn WinForms để có thể biên dịch và
    /// kiểm chứng với .NET Framework 4.6.2 / C# 6. Ánh xạ tương đương sang
    /// DevExpress (GridControl, TextEdit, LookUpEdit, DateEdit, SimpleButton,
    /// XtraForm, DXErrorProvider) được mô tả trong báo cáo.
    /// </summary>
    public sealed class ShellForm : Form
    {
        private const string PageId = "mds.materials.list";

        private readonly SduiClient _client;

        private readonly Label _headerLabel;
        private readonly Label _badgeLabel;
        private readonly FlowLayoutPanel _toolbarPanel;
        private readonly DataGridView _grid;
        private readonly Panel _footerPanel;
        private readonly Label _pagerInfo;
        private readonly Label _pageIndicator;
        private readonly Button _prevButton;
        private readonly Button _nextButton;
        private readonly Label _statusLabel;

        private readonly List<ToolbarItem> _toolbarItems = new List<ToolbarItem>();
        private readonly List<UiColumn> _columns = new List<UiColumn>();
        private readonly Dictionary<string, List<LookupItem>> _lookups = new Dictionary<string, List<LookupItem>>();

        private PageSessionResponse _session;
        private UiPageDefinition _definition;
        private UiNode _gridNode;
        private UiDataSource _gridDataSource;
        private string _renderedVersion;
        private bool _offline;
        private bool _busy;
        private bool _suppressSelection;
        private int _page = 1;
        private int _pageSize = 50;
        private int _totalCount;
        private int _totalPages = 1;
        private string _sortField;
        private string _sortDirection = "asc";
        private string _selectedId;
        private string _lastNetworkError;
        private List<Dictionary<string, string>> _rows = new List<Dictionary<string, string>>();

        public ShellForm(SduiClient client)
        {
            _client = client;

            Text = "SDUI PoC - WinForms Renderer (net462 / C# 6)";
            Width = 1180;
            Height = 720;
            MinimumSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9F);
            BackColor = Color.FromArgb(243, 245, 248);

            // ---- Top bar -------------------------------------------------
            var topBar = new FlowLayoutPanel();
            topBar.Dock = DockStyle.Top;
            topBar.Height = 46;
            topBar.BackColor = Color.FromArgb(15, 23, 42);
            topBar.FlowDirection = FlowDirection.LeftToRight;
            topBar.WrapContents = false;
            topBar.Padding = new Padding(12, 11, 12, 6);

            _headerLabel = new Label();
            _headerLabel.AutoSize = true;
            _headerLabel.ForeColor = Color.White;
            _headerLabel.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            _headerLabel.Margin = new Padding(0, 0, 16, 0);
            _headerLabel.Text = "SDUI PoC";

            _badgeLabel = new Label();
            _badgeLabel.AutoSize = true;
            _badgeLabel.ForeColor = Color.FromArgb(251, 191, 36);
            _badgeLabel.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            _badgeLabel.Margin = new Padding(0, 4, 0, 0);
            _badgeLabel.Text = string.Empty;

            topBar.Controls.Add(_headerLabel);
            topBar.Controls.Add(_badgeLabel);

            // ---- Toolbar (dựng động từ UI Definition) --------------------
            _toolbarPanel = new FlowLayoutPanel();
            _toolbarPanel.Dock = DockStyle.Top;
            _toolbarPanel.Height = 48;
            _toolbarPanel.BackColor = Color.White;
            _toolbarPanel.FlowDirection = FlowDirection.LeftToRight;
            _toolbarPanel.WrapContents = false;
            _toolbarPanel.Padding = new Padding(12, 9, 12, 6);

            // ---- Grid ----------------------------------------------------
            _grid = new DataGridView();
            _grid.Dock = DockStyle.Fill;
            _grid.BackgroundColor = Color.White;
            _grid.BorderStyle = BorderStyle.None;
            _grid.AutoGenerateColumns = false;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.MultiSelect = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _grid.ColumnHeadersHeight = 34;
            _grid.RowTemplate.Height = 28;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 252);
            _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            _grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            _grid.DefaultCellStyle.Font = new Font("Segoe UI", 9F);
            _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(232, 239, 255);
            _grid.DefaultCellStyle.SelectionForeColor = Color.FromArgb(31, 41, 55);
            _grid.SelectionChanged += OnGridSelectionChanged;
            _grid.CurrentCellChanged += OnGridSelectionChanged;
            _grid.CellDoubleClick += OnGridCellDoubleClick;
            _grid.ColumnHeaderMouseClick += OnGridColumnHeaderMouseClick;

            var gridHost = new Panel();
            gridHost.Dock = DockStyle.Fill;
            gridHost.Padding = new Padding(12, 10, 12, 8);
            gridHost.BackColor = Color.FromArgb(243, 245, 248);
            gridHost.Controls.Add(_grid);

            // ---- Footer (pager) -----------------------------------------
            _footerPanel = new Panel();
            _footerPanel.Dock = DockStyle.Bottom;
            _footerPanel.Height = 44;
            _footerPanel.BackColor = Color.White;
            _footerPanel.Padding = new Padding(12, 7, 12, 7);

            var pagerLeft = new FlowLayoutPanel();
            pagerLeft.Dock = DockStyle.Left;
            pagerLeft.AutoSize = true;
            pagerLeft.FlowDirection = FlowDirection.LeftToRight;
            pagerLeft.WrapContents = false;
            pagerLeft.BackColor = Color.White;

            _pagerInfo = new Label();
            _pagerInfo.AutoSize = true;
            _pagerInfo.ForeColor = Color.FromArgb(71, 85, 105);
            _pagerInfo.Margin = new Padding(0, 7, 14, 0);
            _pagerInfo.Text = "Tổng 0 bản ghi";

            _pageIndicator = new Label();
            _pageIndicator.AutoSize = true;
            _pageIndicator.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            _pageIndicator.ForeColor = Color.FromArgb(31, 41, 55);
            _pageIndicator.Margin = new Padding(0, 7, 0, 0);
            _pageIndicator.Text = "Trang 1 / 1";

            pagerLeft.Controls.Add(_pagerInfo);
            pagerLeft.Controls.Add(_pageIndicator);

            var pagerRight = new FlowLayoutPanel();
            pagerRight.Dock = DockStyle.Right;
            pagerRight.AutoSize = true;
            pagerRight.FlowDirection = FlowDirection.LeftToRight;
            pagerRight.WrapContents = false;
            pagerRight.BackColor = Color.White;

            _prevButton = new Button();
            _prevButton.Text = "Trước";
            _prevButton.Width = 72;
            _prevButton.Height = 28;
            _prevButton.FlatStyle = FlatStyle.Flat;
            _prevButton.Margin = new Padding(0, 0, 8, 0);
            _prevButton.Click += delegate(object s, EventArgs e)
            {
                RunSafeAsync(delegate { return LoadRowsAsync(_page - 1); });
            };

            _nextButton = new Button();
            _nextButton.Text = "Sau";
            _nextButton.Width = 72;
            _nextButton.Height = 28;
            _nextButton.FlatStyle = FlatStyle.Flat;
            _nextButton.Margin = new Padding(0, 0, 0, 0);
            _nextButton.Click += delegate(object s, EventArgs e)
            {
                RunSafeAsync(delegate { return LoadRowsAsync(_page + 1); });
            };

            pagerRight.Controls.Add(_prevButton);
            pagerRight.Controls.Add(_nextButton);

            _footerPanel.Controls.Add(pagerLeft);
            _footerPanel.Controls.Add(pagerRight);

            // ---- Status bar ----------------------------------------------
            _statusLabel = new Label();
            _statusLabel.Dock = DockStyle.Bottom;
            _statusLabel.Height = 24;
            _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            _statusLabel.BackColor = Color.FromArgb(241, 245, 249);
            _statusLabel.ForeColor = Color.FromArgb(71, 85, 105);
            _statusLabel.Padding = new Padding(12, 0, 12, 0);
            _statusLabel.Text = "Sẵn sàng.";

            // Thứ tự Add quyết định thứ tự dock (control thêm sau được dock trước).
            Controls.Add(gridHost);
            Controls.Add(_footerPanel);
            Controls.Add(_statusLabel);
            Controls.Add(_toolbarPanel);
            Controls.Add(topBar);

            Load += delegate(object sender, EventArgs e)
            {
                RunSafeAsync(delegate { return LoadPageAsync(true); });
            };
        }

        // Mọi luồng async void từ event handler phải đi qua đây để không có
        // exception nào thoát ra message loop (tránh crash ứng dụng WinForms).
        private async void RunSafeAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                SetStatus("Lỗi không mong đợi: " + ex.Message, true);
            }
        }

        private static bool IsVersionConflict(SduiApiException ex)
        {
            return ex != null &&
                (ex.ErrorCode == "UI_VERSION_CONFLICT" || ex.ErrorCode == "UI_VERSION_REVOKED");
        }

        // -----------------------------------------------------------------
        // Thuộc tính & helper
        // -----------------------------------------------------------------
        private string SelectedRowId
        {
            get
            {
                if (_grid.CurrentRow != null && _grid.CurrentRow.Tag != null) return _grid.CurrentRow.Tag as string;
                if (_grid.SelectedRows.Count > 0 && _grid.SelectedRows[0].Tag != null) return _grid.SelectedRows[0].Tag as string;
                return null;
            }
        }

        private static string GetValue(Dictionary<string, string> row, string key)
        {
            if (row == null || string.IsNullOrEmpty(key)) return string.Empty;
            string value;
            return row.TryGetValue(key, out value) && value != null ? value : string.Empty;
        }

        private Dictionary<string, string> SelectedRow()
        {
            if (string.IsNullOrEmpty(_selectedId)) return null;
            foreach (var row in _rows)
            {
                if (string.Equals(GetValue(row, "id"), _selectedId, StringComparison.Ordinal)) return row;
            }
            return null;
        }

        private static UiNode FindNode(UiNode node, string type)
        {
            if (node == null) return null;
            if (node.Type == type) return node;
            if (node.Children != null)
            {
                foreach (var child in node.Children)
                {
                    var found = FindNode(child, type);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private void SetStatus(string message)
        {
            SetStatus(message, false);
        }

        private void SetStatus(string message, bool isError)
        {
            _statusLabel.Text = message ?? string.Empty;
            _statusLabel.ForeColor = isError ? Color.FromArgb(185, 28, 28) : Color.FromArgb(71, 85, 105);
        }

        // -----------------------------------------------------------------
        // Luồng tải trang: session -> definition -> render -> query
        // -----------------------------------------------------------------
        private async Task LoadPageAsync(bool initial)
        {
            SetStatus("Đang thiết lập phiên và tải UI Definition...");
            _offline = false;

            PageSessionResponse session = null;
            try
            {
                session = await _client.GetSessionAsync(PageId);
                _client.SaveSessionCache(session);
            }
            catch (SduiApiException ex)
            {
                if (ex.IsNetworkError)
                {
                    var cachedSession = _client.ReadSessionCache(PageId);
                    if (cachedSession != null)
                    {
                        session = cachedSession;
                        _offline = true;
                        _lastNetworkError = ex.Message;
                    }
                    else
                    {
                        SetStatus(ex.Message, true);
                        MessageBox.Show(this, ex.Message, "Lỗi kết nối", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                }
                else
                {
                    SetStatus(ex.Message, true);
                    MessageBox.Show(this, ex.Message, "Không thể mở trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message, true);
                return;
            }

            UiPageDefinition definition = null;
            try
            {
                if (_offline)
                {
                    definition = _client.ReadCachedDefinition(session);
                    if (definition == null)
                    {
                        SetStatus("Không có UI Definition trong cache cho phiên bản " + session.Version + ".", true);
                        return;
                    }
                }
                else
                {
                    definition = await _client.GetDefinitionAsync(session);
                    if (_client.LastDefinitionFromCache)
                    {
                        _offline = true;
                    }
                }
            }
            catch (SduiApiException ex2)
            {
                SetStatus(ex2.Message, true);
                MessageBox.Show(this, ex2.Message, "Không tải được UI Definition", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            catch (Exception ex2)
            {
                SetStatus("Không tải được UI Definition: " + ex2.Message, true);
                return;
            }

            _session = session;
            _definition = definition;
            _badgeLabel.Text = _offline ? "NGOẠI TUYẾN - DÙNG CACHE (CHỈ ĐỌC)" : string.Empty;
            _headerLabel.Text = (string.IsNullOrEmpty(definition.Title) ? definition.Id : definition.Title) +
                "   [v" + session.Version + " | " + _client.User +
                (session.Channel == "preview" ? " | preview" : string.Empty) + "]";

            bool needsRender = initial || _renderedVersion != session.Version;
            if (needsRender)
            {
                BuildPage(definition);
                _renderedVersion = session.Version;
            }
            ApplyEffectivePermissions(session.EffectivePermissions);
            UpdateToolbarState();

            if (_offline)
            {
                _rows = new List<Dictionary<string, string>>();
                RenderRows();
                UpdatePager();
                SetStatus("Ngoại tuyến: hiển thị UI Definition đã cache. Không tải được dữ liệu máy chủ." + (string.IsNullOrEmpty(_lastNetworkError) ? string.Empty : " (" + _lastNetworkError + ")"), true);
                return;
            }
            await LoadRowsAsync(1);
        }

        // -----------------------------------------------------------------
        // Dựng trang động từ UI Definition
        // -----------------------------------------------------------------
        private void BuildPage(UiPageDefinition definition)
        {
            _toolbarItems.Clear();
            _lookups.Clear();
            _selectedId = null;
            _page = 1;
            _rows = new List<Dictionary<string, string>>();

            // Toolbar
            _toolbarPanel.SuspendLayout();
            _toolbarPanel.Controls.Clear();
            var toolbarNode = FindNode(definition.Layout, "toolbar");
            if (toolbarNode != null && toolbarNode.Children != null)
            {
                foreach (var btnNode in toolbarNode.Children)
                {
                    UiActionDefinition action = null;
                    if (!string.IsNullOrEmpty(btnNode.Action) && definition.Actions != null)
                    {
                        definition.Actions.TryGetValue(btnNode.Action, out action);
                    }

                    var button = new Button();
                    button.Text = string.IsNullOrEmpty(btnNode.Label) ? btnNode.Id : btnNode.Label;
                    button.AutoSize = true;
                    button.MinimumSize = new Size(84, 30);
                    button.Height = 30;
                    button.Margin = new Padding(0, 0, 8, 0);
                    button.FlatStyle = FlatStyle.Flat;
                    button.UseVisualStyleBackColor = false;
                    if (btnNode.Style == "danger")
                    {
                        button.BackColor = Color.FromArgb(254, 242, 242);
                        button.ForeColor = Color.FromArgb(185, 28, 28);
                        button.FlatAppearance.BorderColor = Color.FromArgb(248, 180, 180);
                    }
                    else if (btnNode.Style == "primary")
                    {
                        button.BackColor = Color.FromArgb(29, 78, 216);
                        button.ForeColor = Color.White;
                        button.FlatAppearance.BorderColor = Color.FromArgb(29, 78, 216);
                    }
                    else
                    {
                        button.BackColor = Color.White;
                        button.ForeColor = Color.FromArgb(31, 41, 55);
                        button.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
                    }
                    var captured = btnNode;
                    button.Click += delegate(object s, EventArgs e)
                    {
                        RunSafeAsync(delegate { return OnToolbarActionAsync(captured); });
                    };
                    _toolbarPanel.Controls.Add(button);
                    _toolbarItems.Add(new ToolbarItem { Button = button, Node = btnNode, Action = action });
                }
            }
            _toolbarPanel.ResumeLayout();

            // Grid: tạo cột theo dataGrid.columns
            _gridNode = FindNode(definition.Layout, "dataGrid");
            _gridDataSource = null;
            _grid.Columns.Clear();
            _grid.Rows.Clear();
            _columns.Clear();

            if (_gridNode != null && definition.DataSources != null)
            {
                UiDataSource dataSource;
                if (definition.DataSources.TryGetValue(_gridNode.DataSource, out dataSource))
                {
                    _gridDataSource = dataSource;
                    _pageSize = dataSource.PageSize > 0 ? dataSource.PageSize : 50;
                    string sortField = null;
                    string sortDirection = "asc";
                    if (dataSource.DefaultSort != null && dataSource.DefaultSort.Count > 0)
                    {
                        sortField = dataSource.DefaultSort[0].Field;
                        if (!string.IsNullOrEmpty(dataSource.DefaultSort[0].Direction)) sortDirection = dataSource.DefaultSort[0].Direction;
                    }
                    _sortField = sortField;
                    _sortDirection = sortDirection;
                }
                if (_gridNode.Columns != null)
                {
                    foreach (var col in _gridNode.Columns)
                    {
                        var column = new DataGridViewTextBoxColumn();
                        column.Name = col.Field;
                        column.HeaderText = string.IsNullOrEmpty(col.Label) ? col.Field : col.Label;
                        column.FillWeight = col.Width > 0 ? col.Width : 140;
                        column.SortMode = DataGridViewColumnSortMode.NotSortable;
                        column.ReadOnly = true;
                        _grid.Columns.Add(column);
                        _columns.Add(col);
                    }
                }
            }
            UpdateSortGlyphs();
            UpdatePager();

            // Semantic props (mọi renderer hiểu) + rendererHints namespace "winforms".
            _grid.RowHeadersVisible = false;
            _grid.ColumnHeadersHeight = 34;
            _grid.RowTemplate.Height = 28;
            _grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle();
            if (_gridNode != null)
            {
                if (_gridNode.Dense)
                {
                    _grid.RowTemplate.Height = 24;
                }
                if (_gridNode.StripedRows)
                {
                    _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(247, 249, 252);
                }
                var hints = GetRendererHints(_gridNode, "winforms");
                int headerHeight;
                if (TryGetHintInt(hints, "columnHeadersHeight", out headerHeight) && headerHeight >= 20 && headerHeight <= 80)
                {
                    _grid.ColumnHeadersHeight = headerHeight;
                }
                bool rowHeaders;
                if (TryGetHintBool(hints, "rowHeadersVisible", out rowHeaders))
                {
                    _grid.RowHeadersVisible = rowHeaders;
                }
            }
        }

        private static Dictionary<string, string> GetRendererHints(UiNode node, string renderer)
        {
            if (node == null || node.RendererHints == null) return null;
            Dictionary<string, string> hints;
            return node.RendererHints.TryGetValue(renderer, out hints) ? hints : null;
        }

        private static bool TryGetHintInt(Dictionary<string, string> hints, string key, out int value)
        {
            value = 0;
            if (hints == null) return false;
            string raw;
            if (!hints.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return false;
            return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryGetHintBool(Dictionary<string, string> hints, string key, out bool value)
        {
            value = false;
            if (hints == null) return false;
            string raw;
            if (!hints.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return false;
            return bool.TryParse(raw.Trim(), out value);
        }

        private void UpdateSortGlyphs()
        {
            for (int i = 0; i < _columns.Count && i < _grid.Columns.Count; i++)
            {
                var col = _columns[i];
                string header = string.IsNullOrEmpty(col.Label) ? col.Field : col.Label;
                if (col.Sortable && _sortField == col.Field)
                {
                    header += _sortDirection == "asc" ? "  \u25B2" : "  \u25BC";
                }
                _grid.Columns[i].HeaderText = header;
            }
        }

        private void UpdatePager()
        {
            _pagerInfo.Text = string.Format(CultureInfo.InvariantCulture, "Tổng {0:N0} bản ghi - {1} dòng/trang", _totalCount, _pageSize);
            _pageIndicator.Text = string.Format(CultureInfo.InvariantCulture, "Trang {0} / {1}", _page, _totalPages);
            _prevButton.Enabled = !_offline && !_busy && _page > 1;
            _nextButton.Enabled = !_offline && !_busy && _page < _totalPages;
        }

        // -----------------------------------------------------------------
        // Phân quyền (chỉ cho UX; server vẫn kiểm tra mỗi request)
        // -----------------------------------------------------------------
        private bool Can(string permission)
        {
            if (string.IsNullOrEmpty(permission)) return true;
            if (_session == null || _session.EffectivePermissions == null) return false;
            return _session.EffectivePermissions.Contains(permission);
        }

        private bool EvalPredicate(UiPredicate predicate)
        {
            if (predicate == null) return true;
            if (!string.IsNullOrEmpty(predicate.Permission)) return Can(predicate.Permission);
            if (predicate.All != null && predicate.All.Count > 0)
            {
                foreach (var p in predicate.All) if (!EvalPredicate(p)) return false;
                return true;
            }
            if (predicate.Any != null && predicate.Any.Count > 0)
            {
                foreach (var p in predicate.Any) if (EvalPredicate(p)) return true;
                return false;
            }
            if (predicate.Not != null) return !EvalPredicate(predicate.Not);
            return true;
        }

        private void ApplyEffectivePermissions(List<string> permissions)
        {
            if (_session != null)
            {
                _session.EffectivePermissions = permissions ?? new List<string>();
            }
            UpdateToolbarState();
        }

        private void UpdateToolbarState()
        {
            foreach (var item in _toolbarItems)
            {
                bool visible = EvalPredicate(item.Node.VisibleWhen) && (item.Action == null || Can(item.Action.Permission));
                item.Button.Visible = visible;
                bool needsSelection = item.Node.RequiresSelection;
                item.Button.Enabled = visible && !_offline && !_busy && !(needsSelection && string.IsNullOrEmpty(_selectedId));
            }
            _prevButton.Enabled = !_offline && !_busy && _page > 1;
            _nextButton.Enabled = !_offline && !_busy && _page < _totalPages;
        }

        // -----------------------------------------------------------------
        // Grid: render & selection (chỉ cập nhật vùng dữ liệu)
        // -----------------------------------------------------------------
        private string FormatCell(UiColumn col, string value)
        {
            if (value == null) return string.Empty;
            if (col.Type == "enum" && col.Options != null)
            {
                foreach (var option in col.Options)
                {
                    if (option.Value == value) return option.Label;
                }
            }
            if (col.Type == "datetime")
            {
                DateTime dt;
                if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                {
                    DateTime local = dt.Kind == DateTimeKind.Utc ? dt.ToLocalTime() : dt;
                    if (col.Format == "dd/MM/yyyy") return local.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
                    return local.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
                }
            }
            return value;
        }

        private void RenderRows()
        {
            _suppressSelection = true;
            try
            {
                _grid.SuspendLayout();
                _grid.Rows.Clear();
                foreach (var row in _rows)
                {
                    int index = _grid.Rows.Add();
                    DataGridViewRow gridRow = _grid.Rows[index];
                    gridRow.Tag = GetValue(row, "id");
                    for (int c = 0; c < _columns.Count && c < _grid.Columns.Count; c++)
                    {
                        string value;
                        row.TryGetValue(_columns[c].Field, out value);
                        gridRow.Cells[c].Value = FormatCell(_columns[c], value);
                    }
                }

                bool restored = false;
                if (!string.IsNullOrEmpty(_selectedId))
                {
                    foreach (DataGridViewRow gridRow in _grid.Rows)
                    {
                        if (string.Equals(gridRow.Tag as string, _selectedId, StringComparison.Ordinal))
                        {
                            gridRow.Selected = true;
                            _grid.CurrentCell = gridRow.Cells[0];
                            restored = true;
                            break;
                        }
                    }
                }
                if (!restored)
                {
                    _selectedId = null;
                    _grid.ClearSelection();
                    _grid.CurrentCell = null;
                }
            }
            finally
            {
                _grid.ResumeLayout();
                _suppressSelection = false;
            }
            _selectedId = SelectedRowId;
        }

        private void OnGridSelectionChanged(object sender, EventArgs e)
        {
            if (_suppressSelection) return;
            _selectedId = SelectedRowId;
            UpdateToolbarState();
        }

        private void OnGridColumnHeaderMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (_offline || _gridDataSource == null) return;
            if (e.ColumnIndex < 0 || e.ColumnIndex >= _columns.Count) return;
            var col = _columns[e.ColumnIndex];
            if (!col.Sortable) return;

            if (_sortField == col.Field)
            {
                _sortDirection = _sortDirection == "asc" ? "desc" : "asc";
            }
            else
            {
                _sortField = col.Field;
                _sortDirection = "asc";
            }
            UpdateSortGlyphs();
            RunSafeAsync(delegate { return LoadRowsAsync(1); });
        }

        private void OnGridCellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            foreach (var item in _toolbarItems)
            {
                if (!item.Button.Visible || !item.Button.Enabled || item.Action == null) continue;
                if (item.Action.Type == "openForm" && item.Action.Mode == "edit")
                {
                    var captured = item.Node;
                    RunSafeAsync(delegate { return OnToolbarActionAsync(captured); });
                    return;
                }
            }
        }

        // -----------------------------------------------------------------
        // Query dữ liệu (phân trang phía server)
        // -----------------------------------------------------------------
        private async Task LoadRowsAsync(int targetPage)
        {
            if (_offline)
            {
                SetStatus("Ngoại tuyến: chỉ hiển thị dữ liệu đã có.", true);
                return;
            }
            if (_gridNode == null || _gridDataSource == null || _session == null) return;
            if (_busy) return;

            _busy = true;
            UpdateToolbarState();
            try
            {
                DateTime started = DateTime.UtcNow;
                SetStatus("Đang tải dữ liệu...");
                var request = new QueryRequest();
                request.DefinitionVersion = _session.Version;
                request.Page = targetPage > 0 ? targetPage : 1;
                request.PageSize = _pageSize;
                request.SortField = _sortField;
                request.SortDirection = _sortDirection;

                QueryResponse response;
                try
                {
                    response = await _client.QueryAsync(PageId, _gridNode.DataSource, request);
                }
                catch (SduiApiException ex)
                {
                    if (IsVersionConflict(ex))
                    {
                        _busy = false;
                        MessageBox.Show(this, "Phiên bản giao diện đã thay đổi. Đang tải lại...", "Phiên bản mới", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        await LoadPageAsync(false);
                        return;
                    }
                    SetStatus(ex.Message, true);
                    MessageBox.Show(this, ex.Message, "Không tải được dữ liệu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                _rows = response.Items ?? new List<Dictionary<string, string>>();
                _page = response.Page;
                _pageSize = response.PageSize;
                _totalCount = response.TotalCount;
                _totalPages = response.TotalPages;
                RenderRows();
                UpdatePager();
                UpdateToolbarState();
                double elapsed = (DateTime.UtcNow - started).TotalMilliseconds;
                SetStatus(string.Format(CultureInfo.InvariantCulture, "Đã tải {0} / {1:N0} bản ghi ({2:F0} ms, gọi localhost).", _rows.Count, _totalCount, elapsed));
            }
            finally
            {
                _busy = false;
                UpdateToolbarState();
            }
        }

        // -----------------------------------------------------------------
        // Toolbar action: openForm / command
        // -----------------------------------------------------------------
        private async Task OnToolbarActionAsync(UiNode node)
        {
            if (node == null || _definition == null) return;
            UiActionDefinition action = null;
            if (string.IsNullOrEmpty(node.Action) || _definition.Actions == null || !_definition.Actions.TryGetValue(node.Action, out action))
            {
                return;
            }
            if (_offline)
            {
                MessageBox.Show(this, "Đang ngoại tuyến: không thể thao tác.", "Ngoại tuyến", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (node.RequiresSelection && string.IsNullOrEmpty(_selectedId))
            {
                MessageBox.Show(this, "Hãy chọn một dòng.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (action.Type == "openForm")
            {
                await OpenFormAsync(node, action);
            }
            else if (action.Type == "command")
            {
                await RunCommandAsync(node, action);
            }
        }

        private async Task RunCommandAsync(UiNode node, UiActionDefinition action)
        {
            if (action.Confirm != null)
            {
                string title = string.IsNullOrEmpty(action.Confirm.Title) ? "Xác nhận" : action.Confirm.Title;
                var confirm = MessageBox.Show(this, action.Confirm.Message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes) return;
            }

            var request = new ActionRequest();
            request.DefinitionVersion = _session.Version;
            request.IdempotencyKey = Guid.NewGuid().ToString("N");
            // Quy ước: command có requiresSelection nhận RecordId + RowVersion của dòng đang chọn.
            var selected = SelectedRow();
            if (node.RequiresSelection && selected != null)
            {
                request.RecordId = GetValue(selected, "id");
                request.RowVersion = GetValue(selected, "rowVersion");
            }

            _busy = true;
            UpdateToolbarState();
            try
            {
                var response = await _client.ActionAsync(PageId, node.Action, request);
                if (response != null)
                {
                    ApplyEffectivePermissions(response.EffectivePermissions);
                    if (!string.IsNullOrEmpty(response.Message)) SetStatus(response.Message);
                    await RefreshIfRequestedAsync(response);
                }
            }
            catch (SduiApiException ex)
            {
                if (IsVersionConflict(ex))
                {
                    _busy = false;
                    MessageBox.Show(this, "Phiên bản giao diện đã thay đổi. Đang tải lại...", "Phiên bản mới", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    await LoadPageAsync(false);
                    return;
                }
                MessageBox.Show(this, ex.Message, "Không thể thực hiện", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _busy = false;
                UpdateToolbarState();
            }
        }

        private async Task RefreshIfRequestedAsync(ActionResponse response)
        {
            if (response == null || response.Refresh == null || _gridNode == null) return;
            if (response.Refresh.Contains(_gridNode.Id))
            {
                await LoadRowsAsync(_page);
            }
        }

        // -----------------------------------------------------------------
        // Mở form (load record + lookup + dialog + submit)
        // -----------------------------------------------------------------
        private async Task OpenFormAsync(UiNode node, UiActionDefinition action)
        {
            UiFormDefinition formDef = null;
            if (string.IsNullOrEmpty(action.Form) || _definition.Forms == null || !_definition.Forms.TryGetValue(action.Form, out formDef))
            {
                MessageBox.Show(this, "Không tìm thấy form trong UI Definition.", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool isEdit = action.Mode == "edit";
            var selected = SelectedRow();
            if (isEdit && selected == null)
            {
                MessageBox.Show(this, "Hãy chọn một dòng.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var loadRequest = new ActionRequest();
            loadRequest.DefinitionVersion = _session.Version;
            if (isEdit)
            {
                loadRequest.RecordId = GetValue(selected, "id");
                loadRequest.RowVersion = GetValue(selected, "rowVersion");
            }

            ActionResponse loadResponse;
            _busy = true;
            UpdateToolbarState();
            try
            {
                loadResponse = await _client.ActionAsync(PageId, node.Action, loadRequest);
            }
            catch (SduiApiException ex)
            {
                if (IsVersionConflict(ex))
                {
                    _busy = false;
                    MessageBox.Show(this, "Phiên bản giao diện đã thay đổi. Đang tải lại...", "Phiên bản mới", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    await LoadPageAsync(false);
                    return;
                }
                MessageBox.Show(this, ex.Message, "Không thể mở form", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally
            {
                _busy = false;
                UpdateToolbarState();
            }

            if (loadResponse == null || !loadResponse.Ok)
            {
                MessageBox.Show(this, "Máy chủ không trả về dữ liệu form.", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Tải các lookup mà form cần (ví dụ: uom.lookup)
            if (formDef.Fields != null)
            {
                try
                {
                    foreach (var field in formDef.Fields)
                    {
                        if (field.Component == "lookUp" && !string.IsNullOrEmpty(field.DataSource) && !_lookups.ContainsKey(field.DataSource))
                        {
                            var lookup = await _client.LookupAsync(PageId, field.DataSource, _session != null ? _session.Version : null);
                            _lookups[field.DataSource] = lookup.Items ?? new List<LookupItem>();
                        }
                    }
                }
                catch (SduiApiException lkEx)
                {
                    MessageBox.Show(this, lkEx.Message, "Không tải được lookup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            var record = loadResponse.Record ?? new Dictionary<string, string>();
            string rowVersion = loadResponse.RowVersion;
            ActionResponse submitResponse = null;
            string submitMessage = null;

            var dialog = new FormDialog(
                formDef,
                record,
                isEdit,
                _lookups,
                async delegate(Dictionary<string, string> values)
                {
                    var submitRequest = new ActionRequest();
                    submitRequest.DefinitionVersion = _session.Version;
                    submitRequest.Payload = values;
                    submitRequest.IdempotencyKey = Guid.NewGuid().ToString("N");
                    if (isEdit)
                    {
                        submitRequest.RecordId = GetValue(record, "id");
                        submitRequest.RowVersion = rowVersion;
                    }
                    try
                    {
                        var response = await _client.ActionAsync(PageId, action.SubmitAction, submitRequest);
                        submitResponse = response;
                        submitMessage = response != null ? response.Message : null;
                        return new FormSubmitResult { Success = true, Message = submitMessage, Response = response };
                    }
                    catch (SduiApiException ex)
                    {
                        var result = new FormSubmitResult();
                        result.Success = false;
                        result.Message = ex.Message;
                        result.ErrorCode = ex.ErrorCode;
                        result.CloseDialog = IsVersionConflict(ex);
                        if (ex.FieldErrors != null)
                        {
                            foreach (var fieldError in ex.FieldErrors)
                            {
                                result.FieldErrors[fieldError.Field] = fieldError.Message;
                            }
                        }
                        return result;
                    }
                });

            var dialogResult = dialog.ShowDialog(this);
            if (dialogResult == DialogResult.OK && submitResponse != null)
            {
                ApplyEffectivePermissions(submitResponse.EffectivePermissions);
                if (!string.IsNullOrEmpty(submitMessage)) SetStatus(submitMessage);
                await RefreshIfRequestedAsync(submitResponse);
            }
            else if (dialog.LastResult != null && dialog.LastResult.CloseDialog)
            {
                MessageBox.Show(this, "Phiên bản giao diện đã thay đổi. Đang tải lại...", "Phiên bản mới", MessageBoxButtons.OK, MessageBoxIcon.Information);
                await LoadPageAsync(false);
            }
        }

        private sealed class ToolbarItem
        {
            public Button Button { get; set; }
            public UiNode Node { get; set; }
            public UiActionDefinition Action { get; set; }
        }
    }
}
