using System.Drawing;
using System.IO;
using System.Windows.Forms;
using DXP;
using EcadMcadBridge.Altium.Application;
using EcadMcadBridge.Altium.UI;

namespace CSharpPlugin
{
    /// <summary>Dockable ECAD-MCAD Bridge panel; presentation logic lives in the UI presenter.</summary>
    internal sealed class BridgePanelForm : ServerPanelForm
    {
        public const string PanelName = "EcadMcadBridgePanel";
        public const string Caption = "ECAD-MCAD Bridge";

        private readonly BridgePanelPresenter _presenter;
        private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
        private readonly Label _project = new() { AutoSize = true };
        private readonly Label _board = new() { AutoSize = true };
        private readonly Label _solidWorks = new() { AutoSize = true };
        private readonly Label _sync = new() { AutoSize = true };
        private readonly Label _status = new() { AutoSize = false, Dock = DockStyle.Fill };
        private readonly Label _executionResult = new() { AutoSize = true };
        private readonly Label _assemblyInfo = new() { AutoSize = true };
        private readonly TextBox _assembly = new() { Width = 360 };
        private readonly TextBox _search = new() { Width = 150 };
        private readonly ComboBox _side = new() { Width = 90, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _syncFilter = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _changeGroup = new() { Width = 130, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _changeSearch = new() { Width = 140 };
        private readonly DataGridView _components = CreateGrid();
        private readonly DataGridView _changes = CreateGrid();
        private readonly DataGridView _geometry = CreateGrid();
        private readonly DataGridView _execution = CreateGrid();
        private readonly DataGridView _assemblyGrid = CreateGrid();
        private readonly DataGridView _log = CreateGrid();
        private readonly TextBox _details = new()
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            Dock = DockStyle.Fill,
            WordWrap = false,
        };
        private readonly Button _refresh = new() { Text = "Refresh", AutoSize = true };
        private readonly Button _prepare = new() { Text = "Prepare Geometry", AutoSize = true };
        private readonly Button _preview = new() { Text = "Refresh Preview", AutoSize = true };
        private readonly Button _previewSelected = new() { Text = "Preview Selected", AutoSize = true };
        private readonly Button _synchronize = new() { Text = "Synchronize", AutoSize = true };
        private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true };
        private readonly Button _reconcile = new() { Text = "Reconcile", AutoSize = true };
        private readonly Button _report = new() { Text = "Open Report", AutoSize = true };
        private readonly Button _browseAssembly = new() { Text = "...", Width = 30 };
        private readonly Button _exclude = new() { Text = "Exclude from Preview", AutoSize = true };
        private readonly Button _include = new() { Text = "Include", AutoSize = true };
        private readonly Button _clearExclusions = new() { Text = "Clear Exclusions", AutoSize = true };
        private readonly Button _selectAll = new() { Text = "All", AutoSize = true };
        private readonly Button _selectChanged = new() { Text = "Changed", AutoSize = true };
        private readonly Button _selectMissing = new() { Text = "Missing Geometry", AutoSize = true };
        private readonly Button _selectBlocked = new() { Text = "Blocked", AutoSize = true };
        private readonly Button _clearSelection = new() { Text = "Clear Selection", AutoSize = true };
        private readonly Button _prepareGeometry = new() { Text = "Prepare Selected Geometry", AutoSize = true };
        private readonly Button _retryGeometry = new() { Text = "Retry Failed/Stale", AutoSize = true };
        private readonly Button _geometryReport = new() { Text = "Open Preparation Report", AutoSize = true };
        private readonly ProgressBar _progress = new()
        {
            Style = ProgressBarStyle.Marquee,
            Dock = DockStyle.Fill,
            Visible = false,
        };
        private readonly ContextMenuStrip _componentMenu = new();
        private readonly ContextMenuStrip _changeMenu = new();

        private bool _initialized;
        private bool _loading;

        public BridgePanelForm(BridgePanelPresenter presenter)
        {
            _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
            Text = Caption;
            _executionResult.Font = new Font(Font, FontStyle.Bold);
            BuildLayout();
            BridgeLogger.Write("INFO", "PANEL_FORM_CREATED", "name=" + PanelName);
            BuildColumns();
            BuildContextMenus();
            _side.Items.AddRange(new object[] { "All", "Top", "Bottom" });
            _side.SelectedIndex = 0;
            _changeGroup.Items.AddRange(new object[]
            {
                "All", "Added", "Changed", "Removed", "Unchanged", "Placement changed",
                "Missing geometry", "Identity conflict", "Blocked",
            });
            _changeGroup.SelectedIndex = 0;
            _syncFilter.Items.AddRange(new object[]
            {
                "All", "Synchronized", "Added", "Changed", "Removed", "Placement changed",
                "Missing geometry", "Identity conflict", "Blocked", "Excluded", "Not synced",
            });
            _syncFilter.SelectedIndex = 0;
            WireEvents();
            ApplySettings(presenter.Snapshot.Settings);
            _presenter.Changed += OnPresenterChanged;
            _presenter.Message += OnPresenterMessage;
            Load += async (_, _) =>
            {
                BridgeLogger.Write("INFO", "PANEL_FORM_LOAD", "name=" + PanelName);
                if (_initialized)
                    return;
                _initialized = true;
                await RunAsync(_presenter.InitializeAsync);
            };
            FormClosing += OnFormClosing;
            VisibleChanged += (_, _) =>
                BridgeLogger.Write("INFO", "PANEL_VISIBILITY",
                    "name=" + PanelName + " visible=" + Visible);
            FormClosed += (_, _) =>
            {
                BridgeLogger.Write("INFO", "PANEL_FORM_CLOSED", "name=" + PanelName);
                _presenter.Changed -= OnPresenterChanged;
                _presenter.Message -= OnPresenterMessage;
            };
        }

        private void BuildLayout()
        {
            SuspendLayout();
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                Padding = new Padding(4),
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var status = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                Padding = new Padding(2),
            };
            status.Controls.Add(_project);
            status.Controls.Add(new Label { Text = "  |  ", AutoSize = true });
            status.Controls.Add(_board);
            status.Controls.Add(new Label { Text = "  |  ", AutoSize = true });
            status.Controls.Add(_solidWorks);
            status.Controls.Add(new Label { Text = "  |  ", AutoSize = true });
            status.Controls.Add(_sync);
            root.Controls.Add(status, 0, 0);

            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                Padding = new Padding(2),
            };
            toolbar.Controls.Add(_refresh);
            toolbar.Controls.Add(_prepare);
            toolbar.Controls.Add(_preview);
            toolbar.Controls.Add(_previewSelected);
            toolbar.Controls.Add(_synchronize);
            toolbar.Controls.Add(_cancel);
            toolbar.Controls.Add(_reconcile);
            toolbar.Controls.Add(_report);
            toolbar.Controls.Add(new Label { Text = "Assembly:", AutoSize = true, Padding = new Padding(8, 6, 0, 0) });
            toolbar.Controls.Add(_assembly);
            toolbar.Controls.Add(_browseAssembly);
            toolbar.Controls.Add(new Label { Text = "Search:", AutoSize = true, Padding = new Padding(8, 6, 0, 0) });
            toolbar.Controls.Add(_search);
            toolbar.Controls.Add(new Label { Text = "Side:", AutoSize = true, Padding = new Padding(8, 6, 0, 0) });
            toolbar.Controls.Add(_side);
            toolbar.Controls.Add(new Label { Text = "Sync:", AutoSize = true, Padding = new Padding(8, 6, 0, 0) });
            toolbar.Controls.Add(_syncFilter);
            root.Controls.Add(toolbar, 0, 1);

            var componentPage = new TabPage("Components");
            var componentTools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
            componentTools.Controls.Add(new Label { Text = "Select:", AutoSize = true, Padding = new Padding(2, 6, 0, 0) });
            componentTools.Controls.Add(_selectAll);
            componentTools.Controls.Add(_selectChanged);
            componentTools.Controls.Add(_selectMissing);
            componentTools.Controls.Add(_selectBlocked);
            componentTools.Controls.Add(_clearSelection);
            var componentLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            componentLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            componentLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            componentLayout.Controls.Add(componentTools, 0, 0);
            componentLayout.Controls.Add(_components, 0, 1);
            componentPage.Controls.Add(componentLayout);

            var changePage = new TabPage("Changes");
            var changeTools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
            changeTools.Controls.Add(_exclude);
            changeTools.Controls.Add(_include);
            changeTools.Controls.Add(_clearExclusions);
            changeTools.Controls.Add(new Label { Text = "Group:", AutoSize = true, Padding = new Padding(8, 6, 0, 0) });
            changeTools.Controls.Add(_changeGroup);
            changeTools.Controls.Add(new Label { Text = "Search:", AutoSize = true, Padding = new Padding(8, 6, 0, 0) });
            changeTools.Controls.Add(_changeSearch);
            var changeLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            changeLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            changeLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            changeLayout.Controls.Add(changeTools, 0, 0);
            changeLayout.Controls.Add(_changes, 0, 1);
            changePage.Controls.Add(changeLayout);

            var geometryPage = new TabPage("Geometry");
            var geometryTools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
            geometryTools.Controls.Add(_prepareGeometry);
            geometryTools.Controls.Add(_retryGeometry);
            geometryTools.Controls.Add(_geometryReport);
            var geometryLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            geometryLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            geometryLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            geometryLayout.Controls.Add(geometryTools, 0, 0);
            geometryLayout.Controls.Add(_geometry, 0, 1);
            geometryPage.Controls.Add(geometryLayout);

            var executionPage = new TabPage("Execution");
            var executionLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            executionLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            executionLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            executionLayout.Controls.Add(_executionResult, 0, 0);
            executionLayout.Controls.Add(_execution, 0, 1);
            executionPage.Controls.Add(executionLayout);

            var assemblyPage = new TabPage("Assembly");
            var assemblyLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            assemblyLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            assemblyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            assemblyLayout.Controls.Add(_assemblyInfo, 0, 0);
            assemblyLayout.Controls.Add(_assemblyGrid, 0, 1);
            assemblyPage.Controls.Add(assemblyLayout);

            var logPage = new TabPage("Operation Log");
            logPage.Controls.Add(_log);

            _tabs.TabPages.Add(componentPage);
            _tabs.TabPages.Add(changePage);
            _tabs.TabPages.Add(geometryPage);
            _tabs.TabPages.Add(executionPage);
            _tabs.TabPages.Add(assemblyPage);
            _tabs.TabPages.Add(logPage);
            root.Controls.Add(_tabs, 0, 2);

            var detailsGroup = new GroupBox { Text = "Details", Dock = DockStyle.Fill };
            detailsGroup.Controls.Add(_details);
            root.Controls.Add(detailsGroup, 0, 3);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
            footer.Controls.Add(_status, 0, 0);
            footer.Controls.Add(_progress, 1, 0);
            root.Controls.Add(footer, 0, 4);

            Controls.Add(root);
            ResumeLayout(true);
        }

        private void BuildColumns()
        {
            _components.MultiSelect = true;
            _components.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _components.Columns.Add(Column("Designator", "Designator", 90, sortable: true));
            _components.Columns.Add(Column("ComponentId", "Component ID", 180));
            _components.Columns.Add(Column("Footprint", "Footprint", 130));
            _components.Columns.Add(Column("Side", "Side", 55, sortable: true));
            _components.Columns.Add(Column("X", "X", 65));
            _components.Columns.Add(Column("Y", "Y", 65));
            _components.Columns.Add(Column("Rotation", "Rotation", 65));
            _components.Columns.Add(Column("Geometry", "Geometry", 90, sortable: true));
            _components.Columns.Add(Column("Occurrence", "SOLIDWORKS", 160));
            _components.Columns.Add(Column("Sync", "Sync status", 130, sortable: true));

            _changes.Columns.Add(Column("Excluded", "Preview", 70));
            _changes.Columns.Add(Column("Group", "Group", 100, sortable: true));
            _changes.Columns.Add(Column("Designator", "Designator", 90, sortable: true));
            _changes.Columns.Add(Column("ComponentId", "Component ID", 160));
            _changes.Columns.Add(Column("CurrentOccurrence", "Current occurrence", 140));
            _changes.Columns.Add(Column("ExpectedOccurrence", "Expected occurrence", 140));
            _changes.Columns.Add(Column("CurrentGeometry", "Current geometry", 140));
            _changes.Columns.Add(Column("ExpectedGeometry", "Expected geometry", 140));
            _changes.Columns.Add(Column("CurrentTransform", "Current transform", 160));
            _changes.Columns.Add(Column("ExpectedTransform", "Expected transform", 160));
            _changes.Columns.Add(Column("Reason", "Reason", 320));

            _geometry.Columns.Add(Column("Designator", "Designator", 90, sortable: true));
            _geometry.Columns.Add(Column("ComponentId", "Component ID", 180));
            _geometry.Columns.Add(Column("Geometry", "Geometry", 100, sortable: true));
            _geometry.Columns.Add(Column("Sync", "Sync status", 140, sortable: true));
            _geometry.Columns.Add(Column("Occurrence", "SOLIDWORKS", 180));

            _execution.Columns.Add(Column("Stage", "Stage", 200));
            _execution.Columns.Add(Column("State", "Status", 130));
            _execution.Columns.Add(Column("Summary", "Summary", 520));

            _assemblyGrid.Columns.Add(Column("Occurrence", "Occurrence", 180));
            _assemblyGrid.Columns.Add(Column("Part", "Part", 180));
            _assemblyGrid.Columns.Add(Column("Identity", "ECAD identity", 200));
            _assemblyGrid.Columns.Add(Column("Status", "Status", 180));
            _assemblyGrid.Columns.Add(Column("Fixed", "Fixed", 55));
            _assemblyGrid.Columns.Add(Column("Suppressed", "Suppressed", 80));
            _assemblyGrid.Columns.Add(Column("Transform", "Transform", 200));

            _log.Columns.Add(Column("Time", "Time", 70));
            _log.Columns.Add(Column("Operation", "Operation", 110));
            _log.Columns.Add(Column("Component", "Component", 150));
            _log.Columns.Add(Column("Result", "Result", 90));
            _log.Columns.Add(Column("Message", "Message", 360));
            _log.Columns.Add(Column("ChangeSet", "ChangeSet", 220));
            _log.Columns.Add(Column("Recovery", "Recovery", 110));
        }

        private void BuildContextMenus()
        {
            var prepare = new ToolStripMenuItem("Prepare Geometry");
            prepare.Click += async (_, _) => await PrepareSelectedComponentsAsync();
            var exclude = new ToolStripMenuItem("Exclude from Preview");
            exclude.Click += async (_, _) => await ExcludeSelectedAsync();
            var include = new ToolStripMenuItem("Include in Preview");
            include.Click += async (_, _) => await IncludeSelectedAsync();
            var clear = new ToolStripMenuItem("Clear Selection");
            clear.Click += (_, _) => ClearSelection();
            _componentMenu.Items.AddRange(new ToolStripItem[] { prepare, exclude, include, clear });
            _components.ContextMenuStrip = _componentMenu;

            var changeExclude = new ToolStripMenuItem("Exclude from Preview");
            changeExclude.Click += async (_, _) => await ExcludeSelectedAsync();
            var changeInclude = new ToolStripMenuItem("Include in Preview");
            changeInclude.Click += async (_, _) => await IncludeSelectedAsync();
            var goTo = new ToolStripMenuItem("Go to Component");
            goTo.Click += (_, _) => GoToSelectedChangeComponent();
            _changeMenu.Items.AddRange(new ToolStripItem[] { changeExclude, changeInclude, goTo });
            _changes.ContextMenuStrip = _changeMenu;
        }

        private void WireEvents()
        {
            _refresh.Click += async (_, _) => await RunAsync(_presenter.RefreshAsync);
            _preview.Click += async (_, _) => await RunAsync(_presenter.RefreshPreviewAsync);
            _previewSelected.Click += async (_, _) => await RunAsync(_presenter.RefreshSelectedPreviewAsync);
            _prepare.Click += async (_, _) => await PrepareSelectedComponentsAsync();
            _synchronize.Click += async (_, _) =>
            {
                if (!ConfirmSynchronize())
                    return;
                await RunAsync(_presenter.SynchronizeAsync);
            };
            _cancel.Click += (_, _) => _presenter.Cancel();
            _reconcile.Click += async (_, _) =>
            {
                if (MessageBox.Show(this,
                        "Reconcile the live assembly against the saved preview? This is read-only for the assembly.",
                        Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                await RunAsync(_presenter.ReconcileAsync);
            };
            _report.Click += (_, _) => _presenter.OpenReport();
            _browseAssembly.Click += (_, _) => BrowseAssembly();
            _assembly.KeyDown += (_, eventArgs) =>
            {
                if (eventArgs.KeyCode != Keys.Enter)
                    return;
                eventArgs.SuppressKeyPress = true;
                _presenter.UpdateAssemblyPath(_assembly.Text);
            };
            _assembly.Leave += (_, _) => _presenter.UpdateAssemblyPath(_assembly.Text);
            _search.TextChanged += (_, _) => ApplyFilter();
            _side.SelectedIndexChanged += (_, _) => ApplyFilter();
            _syncFilter.SelectedIndexChanged += (_, _) => ApplyFilter();
            _changeGroup.SelectedIndexChanged += (_, _) =>
            {
                if (!_loading)
                    RenderChanges(_presenter.Snapshot.Changes);
            };
            _changeSearch.TextChanged += (_, _) =>
            {
                if (!_loading)
                    RenderChanges(_presenter.Snapshot.Changes);
            };

            _selectAll.Click += (_, _) => SelectRows(item => true);
            _selectChanged.Click += (_, _) => SelectRows(item => item.IsChangedSinceLastSync);
            _selectMissing.Click += (_, _) => SelectRows(item => item.HasMissingGeometry);
            _selectBlocked.Click += (_, _) => SelectRows(item =>
                item.SyncStatus is BridgeComponentSyncStatus.Blocked
                    or BridgeComponentSyncStatus.IdentityConflict);
            _clearSelection.Click += (_, _) => ClearSelection();

            _exclude.Click += async (_, _) => await ExcludeSelectedAsync();
            _include.Click += async (_, _) => await IncludeSelectedAsync();
            _clearExclusions.Click += async (_, _) => await RunAsync(_presenter.ClearExclusionsAsync);

            _prepareGeometry.Click += async (_, _) => await PrepareGeometryGridSelectionAsync(false);
            _retryGeometry.Click += async (_, _) => await PrepareGeometryGridSelectionAsync(true);
            _geometryReport.Click += (_, _) => _presenter.OpenReport();

            _components.SelectionChanged += (_, _) =>
            {
                _presenter.SetSelection(SelectedDesignators());
                RenderDetails();
                UpdateActionButtons();
            };
            _changes.SelectionChanged += (_, _) =>
            {
                RenderDetails();
                UpdateActionButtons();
            };
            _components.CellMouseDown += (_, eventArgs) =>
            {
                if (eventArgs.Button != MouseButtons.Right || eventArgs.RowIndex < 0)
                    return;
                _components.ClearSelection();
                _components.Rows[eventArgs.RowIndex].Selected = true;
            };
            _changes.CellMouseDown += (_, eventArgs) =>
            {
                if (eventArgs.Button != MouseButtons.Right || eventArgs.RowIndex < 0)
                    return;
                _changes.ClearSelection();
                _changes.Rows[eventArgs.RowIndex].Selected = true;
            };
            _components.SortCompare += ComponentsSortCompare;
            _log.CellDoubleClick += (_, eventArgs) =>
            {
                if (eventArgs.RowIndex < 0)
                    return;
                if (_log.Rows[eventArgs.RowIndex].Tag is BridgeOperationLogEntry entry)
                    _presenter.OpenReport(entry.ReportPath);
            };
            _execution.CellDoubleClick += (_, _) => _presenter.OpenReport();
            _tabs.SelectedIndexChanged += (_, _) =>
            {
                if (!_loading)
                    SaveSettings();
            };
            ResizeEnd += (_, _) => SaveSettings();
        }

        private async Task PrepareSelectedComponentsAsync()
        {
            var designators = SelectedDesignators();
            if (designators.Length == 0)
            {
                MessageBox.Show(this, "Select one or more components in the Components grid.",
                    Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            await RunAsync(() => _presenter.PrepareGeometryAsync(designators));
        }

        private async Task PrepareGeometryGridSelectionAsync(bool retryOnly)
        {
            var rows = _geometry.SelectedRows
                .Cast<DataGridViewRow>()
                .Select(row => row.Tag as BridgeComponentRow)
                .Where(item => item is not null)
                .Select(item => item!)
                .Where(item => !retryOnly || item.Geometry is BridgeGeometryStatus.Failed
                    or BridgeGeometryStatus.Stale
                    or BridgeGeometryStatus.Invalid)
                .Select(item => item.Designator)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (rows.Length == 0)
            {
                MessageBox.Show(this, retryOnly
                        ? "Select one or more Failed/Stale/Invalid geometry rows."
                        : "Select one or more components in the Geometry grid.",
                    Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            await RunAsync(() => _presenter.PrepareGeometryAsync(rows));
        }

        private async Task ExcludeSelectedAsync()
        {
            var designator = SelectedChangeOrComponentDesignator();
            if (string.IsNullOrWhiteSpace(designator))
            {
                MessageBox.Show(this, "Select a component or change first.", Caption,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            await RunAsync(() => _presenter.ExcludeFromPreviewAsync(designator));
        }

        private async Task IncludeSelectedAsync()
        {
            var designator = SelectedChangeOrComponentDesignator();
            if (string.IsNullOrWhiteSpace(designator))
                return;
            await RunAsync(() => _presenter.IncludeInPreviewAsync(designator));
        }

        private string? SelectedChangeOrComponentDesignator()
        {
            if (_changes.SelectedRows.Count > 0
                && _changes.SelectedRows[0].Tag is BridgeChangeRow change
                && !string.IsNullOrWhiteSpace(change.Designator))
                return change.Designator;
            return _components.SelectedRows.Count > 0
                   && _components.SelectedRows[0].Tag is BridgeComponentRow component
                ? component.Designator
                : null;
        }

        private void GoToSelectedChangeComponent()
        {
            if (_changes.SelectedRows.Count == 0
                || _changes.SelectedRows[0].Tag is not BridgeChangeRow change)
                return;
            foreach (DataGridViewRow row in _components.Rows)
            {
                if (row.Tag is BridgeComponentRow component
                    && (string.Equals(component.Designator, change.Designator, StringComparison.Ordinal)
                        || (!string.IsNullOrWhiteSpace(change.ComponentId)
                            && string.Equals(component.ComponentId, change.ComponentId,
                                StringComparison.Ordinal))))
                {
                    _components.ClearSelection();
                    row.Selected = true;
                    _components.FirstDisplayedScrollingRowIndex = row.Index;
                    _tabs.SelectedIndex = 0;
                    RenderDetails();
                    return;
                }
            }
        }

        private void SelectRows(Func<BridgeComponentRow, bool> predicate)
        {
            _components.ClearSelection();
            var selectedAny = false;
            foreach (DataGridViewRow row in _components.Rows)
            {
                if (row.Tag is not BridgeComponentRow component || !predicate(component))
                    continue;
                row.Selected = true;
                selectedAny = true;
            }

            if (!selectedAny)
                _components.ClearSelection();
            _presenter.SetSelection(SelectedDesignators());
            RenderDetails();
        }

        private void ClearSelection()
        {
            _components.ClearSelection();
            _presenter.SetSelection(Array.Empty<string>());
            RenderDetails();
        }

        private void ComponentsSortCompare(object? sender, DataGridViewSortCompareEventArgs e)
        {
            if (e.Column.Name is not ("Designator" or "Side" or "Geometry" or "Sync"))
                return;
            e.SortResult = string.Compare(
                e.CellValue1?.ToString(), e.CellValue2?.ToString(), StringComparison.OrdinalIgnoreCase);
            e.Handled = true;
        }

        private bool ConfirmSynchronize()
        {
            var snapshot = _presenter.Snapshot;
            if (!snapshot.CanSynchronize)
            {
                var blockers = snapshot.BlockedReasons.Count == 0
                    ? "Synchronization is not available."
                    : string.Join(Environment.NewLine, snapshot.BlockedReasons.Take(8));
                MessageBox.Show(this, "Synchronization is blocked:" + Environment.NewLine + blockers,
                    Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            var counts = snapshot.Changes
                .Where(item => !item.Excluded)
                .GroupBy(item => item.GroupText)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => group.Key + ": " + group.Count());
            var excluded = snapshot.Changes.Count(item => item.Excluded);
            var text = "Apply the change set?" + Environment.NewLine + Environment.NewLine +
                       string.Join(Environment.NewLine, counts) +
                       (excluded > 0 ? Environment.NewLine + "Excluded from preview: " + excluded : string.Empty) +
                       Environment.NewLine + Environment.NewLine +
                       snapshot.SyncSummary;
            return MessageBox.Show(this, text, Caption, MessageBoxButtons.YesNo,
                MessageBoxIcon.Question) == DialogResult.Yes;
        }

        private void BrowseAssembly()
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Select the SOLIDWORKS assembly",
                Filter = "SOLIDWORKS assembly (*.SLDASM)|*.SLDASM|All files (*.*)|*.*",
                CheckFileExists = true,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            _assembly.Text = dialog.FileName;
            _presenter.UpdateAssemblyPath(dialog.FileName);
        }

        private void ApplyFilter()
        {
            if (_loading)
                return;
            _presenter.SetFilter(_search.Text, _side.SelectedItem?.ToString(),
                _syncFilter.SelectedItem?.ToString());
        }

        private string[] SelectedDesignators() =>
            _components.SelectedRows
                .Cast<DataGridViewRow>()
                .Select(row => (row.Tag as BridgeComponentRow)?.Designator)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => item!)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

        private async Task RunAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnPresenterChanged(object? sender, BridgePanelSnapshot snapshot)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => Render(snapshot)));
                return;
            }

            Render(snapshot);
        }

        private void OnPresenterMessage(object? sender, string message)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => OnPresenterMessage(sender, message)));
                return;
            }

            _status.Text = message;
        }

        private void UpdateActionButtons()
        {
            var snapshot = _presenter.Snapshot;
            _exclude.Enabled = !snapshot.IsBusy && _changes.SelectedRows.Count > 0;
            _include.Enabled = !snapshot.IsBusy && _changes.SelectedRows.Count > 0;
            _clearExclusions.Enabled = !snapshot.IsBusy
                                       && snapshot.Changes.Any(item => item.Excluded);
        }

        private void Render(BridgePanelSnapshot snapshot)
        {
            _project.Text = "Project: " + (string.IsNullOrWhiteSpace(snapshot.ProjectName)
                ? "—"
                : snapshot.ProjectName);
            _board.Text = "Board: " + (string.IsNullOrWhiteSpace(snapshot.BoardPath)
                ? "—"
                : Path.GetFileName(snapshot.BoardPath));
            _solidWorks.Text = "SOLIDWORKS: " + DescribeSolidWorks(snapshot.SolidWorks);
            _sync.Text = "Sync: " + DescribeState(snapshot.State);
            _sync.ForeColor = ColorFor(snapshot.State);
            _status.Text = snapshot.IsBusy
                ? string.IsNullOrWhiteSpace(snapshot.ProgressText) ? "Working..." : snapshot.ProgressText
                : snapshot.StatusMessage;
            _progress.Visible = snapshot.IsBusy;
            _executionResult.Text = "Final result: " + snapshot.ExecutionResult;

            _refresh.Enabled = !snapshot.IsBusy;
            _preview.Enabled = !snapshot.IsBusy;
            _previewSelected.Enabled = !snapshot.IsBusy;
            _prepare.Enabled = !snapshot.IsBusy && snapshot.PreviewId is not null;
            _synchronize.Enabled = !snapshot.IsBusy && snapshot.CanSynchronize;
            _cancel.Enabled = snapshot.IsBusy;
            _reconcile.Enabled = !snapshot.IsBusy && snapshot.PreviewId is not null;
            _report.Enabled = !snapshot.IsBusy && !string.IsNullOrWhiteSpace(snapshot.LastReportPath);
            _exclude.Enabled = !snapshot.IsBusy && _changes.SelectedRows.Count > 0;
            _include.Enabled = !snapshot.IsBusy && _changes.SelectedRows.Count > 0;
            _clearExclusions.Enabled = !snapshot.IsBusy
                                       && snapshot.Changes.Any(item => item.Excluded);

            if (!_assembly.Focused
                && !string.Equals(_assembly.Text, snapshot.Settings.AssemblyPath, StringComparison.Ordinal))
            {
                _assembly.Text = snapshot.Settings.AssemblyPath ?? string.Empty;
            }

            RenderComponents(snapshot.FilteredComponents);
            RenderChanges(snapshot.Changes);
            RenderGeometry(snapshot.UnpreparedGeometry);
            RenderExecution(snapshot.Execution);
            RenderAssembly(snapshot.Assembly);
            RenderLog(snapshot.Log);
            RenderDetails();
        }

        private void RenderComponents(IReadOnlyList<BridgeComponentRow> rows)
        {
            var selected = SelectedDesignators().ToHashSet(StringComparer.Ordinal);
            _components.SuspendLayout();
            _components.Rows.Clear();
            foreach (var row in rows)
            {
                var index = _components.Rows.Add(
                    row.Designator,
                    row.ComponentId,
                    row.Footprint,
                    row.Side,
                    row.X,
                    row.Y,
                    row.Rotation,
                    row.GeometryText,
                    row.SolidWorksOccurrence,
                    row.SyncStatusText);
                _components.Rows[index].Tag = row;
                if (row.HasIdentityConflict || row.HasMissingGeometry)
                    _components.Rows[index].DefaultCellStyle.BackColor = Color.MistyRose;
                else if (row.Geometry is BridgeGeometryStatus.Failed or BridgeGeometryStatus.Invalid)
                    _components.Rows[index].DefaultCellStyle.BackColor = Color.LightCoral;
                else if (row.IsChangedSinceLastSync)
                    _components.Rows[index].DefaultCellStyle.BackColor = Color.LightGoldenrodYellow;
                if (selected.Contains(row.Designator))
                    _components.Rows[index].Selected = true;
            }

            _components.ResumeLayout();
        }

        private void RenderChanges(IReadOnlyList<BridgeChangeRow> rows)
        {
            var filtered = BridgeUiChangeFilter.Apply(
                rows, _changeGroup.SelectedItem?.ToString(), _changeSearch.Text);
            _changes.SuspendLayout();
            _changes.Rows.Clear();
            foreach (var row in filtered)
            {
                var index = _changes.Rows.Add(
                    row.Excluded ? "Excluded" : string.Empty,
                    row.GroupText,
                    row.Designator,
                    row.ComponentId,
                    row.CurrentOccurrence,
                    row.ExpectedOccurrence,
                    row.CurrentGeometry,
                    row.ExpectedGeometry,
                    row.CurrentTransform,
                    row.ExpectedTransform,
                    row.Reason);
                _changes.Rows[index].Tag = row;
                if (row.Excluded)
                {
                    _changes.Rows[index].DefaultCellStyle.ForeColor = Color.Gray;
                    _changes.Rows[index].DefaultCellStyle.BackColor = Color.WhiteSmoke;
                }
                else if (row.Blocked)
                {
                    _changes.Rows[index].DefaultCellStyle.BackColor = Color.MistyRose;
                }
            }

            _changes.ResumeLayout();
        }

        private void RenderGeometry(IReadOnlyList<BridgeComponentRow> rows)
        {
            _geometry.SuspendLayout();
            _geometry.Rows.Clear();
            foreach (var row in rows)
            {
                var index = _geometry.Rows.Add(
                    row.Designator, row.ComponentId, row.GeometryText, row.SyncStatusText,
                    row.SolidWorksOccurrence);
                _geometry.Rows[index].Tag = row;
                if (row.Geometry is BridgeGeometryStatus.Failed or BridgeGeometryStatus.Invalid)
                    _geometry.Rows[index].DefaultCellStyle.BackColor = Color.MistyRose;
            }

            _geometry.ResumeLayout();
        }

        private void RenderExecution(IReadOnlyList<BridgeExecutionStage> stages)
        {
            _execution.SuspendLayout();
            _execution.Rows.Clear();
            foreach (var stage in stages)
            {
                var index = _execution.Rows.Add(stage.Name, StageText(stage.Status), stage.Summary);
                _execution.Rows[index].Tag = stage;
                if (stage.Status is BridgeExecutionStageStatus.Failed
                    or BridgeExecutionStageStatus.Blocked
                    or BridgeExecutionStageStatus.RecoveryRequired)
                {
                    _execution.Rows[index].DefaultCellStyle.BackColor = Color.MistyRose;
                }
                else if (stage.Status is BridgeExecutionStageStatus.Passed)
                {
                    _execution.Rows[index].DefaultCellStyle.BackColor = Color.Honeydew;
                }
            }

            _execution.ResumeLayout();
        }

        private void RenderAssembly(BridgeAssemblyOverview overview)
        {
            _assemblyInfo.Text =
                "Assembly: " + (string.IsNullOrWhiteSpace(overview.AssemblyPath) ? "—" : overview.AssemblyPath) +
                " | occurrences: " + overview.OccurrenceCount +
                " | ECAD identities: " + overview.EcadIdentityCount +
                " | geometry: " + overview.GeometryVerification +
                " | save/reopen: " + overview.SaveReopenVerification +
                Environment.NewLine +
                "Missing ECAD: " + (overview.MissingEcad.Count == 0
                    ? "none"
                    : string.Join(", ", overview.MissingEcad)) +
                " | Extra occurrences: " + (overview.ExtraOccurrences.Count == 0
                    ? "none"
                    : string.Join(", ", overview.ExtraOccurrences)) +
                " | Identity conflicts: " + (overview.IdentityConflicts.Count == 0
                    ? "none"
                    : string.Join(", ", overview.IdentityConflicts));
            _assemblyGrid.SuspendLayout();
            _assemblyGrid.Rows.Clear();
            foreach (var row in overview.Occurrences)
            {
                var index = _assemblyGrid.Rows.Add(
                    row.OccurrenceName, row.PartFileName, row.Identity, row.Status,
                    row.IsFixed ? "yes" : "no", row.Suppressed ? "yes" : "no", row.Transform);
                _assemblyGrid.Rows[index].Tag = row;
                if (!string.Equals(row.Status, "mapped", StringComparison.Ordinal))
                    _assemblyGrid.Rows[index].DefaultCellStyle.BackColor = Color.MistyRose;
            }

            _assemblyGrid.ResumeLayout();
        }

        private void RenderLog(IReadOnlyList<BridgeOperationLogEntry> entries)
        {
            _log.SuspendLayout();
            _log.Rows.Clear();
            foreach (var entry in entries)
            {
                var index = _log.Rows.Add(
                    entry.TimeText,
                    entry.Operation,
                    entry.Component,
                    entry.Result,
                    entry.Message,
                    entry.ChangeSetId ?? string.Empty,
                    entry.RecoveryState);
                _log.Rows[index].Tag = entry;
                if (string.Equals(entry.RecoveryState, "RecoveryRequired", StringComparison.Ordinal))
                    _log.Rows[index].DefaultCellStyle.BackColor = Color.MistyRose;
            }

            _log.ResumeLayout();
        }

        private void RenderDetails()
        {
            if (_components.SelectedRows.Count > 0
                && _components.SelectedRows[0].Tag is BridgeComponentRow component)
            {
                _details.Text = component.Details;
                return;
            }

            if (_changes.SelectedRows.Count > 0
                && _changes.SelectedRows[0].Tag is BridgeChangeRow change)
            {
                _details.Text = string.Join(Environment.NewLine, new[]
                {
                    "Group: " + change.GroupText,
                    "Designator: " + change.Designator,
                    "Component ID: " + change.ComponentId,
                    "Current occurrence: " + change.CurrentOccurrence,
                    "Expected occurrence: " + change.ExpectedOccurrence,
                    "Current geometry: " + change.CurrentGeometry,
                    "Expected geometry: " + change.ExpectedGeometry,
                    "Current transform: " + change.CurrentTransform,
                    "Expected transform: " + change.ExpectedTransform,
                    "Reason: " + change.Reason,
                    "Reason code: " + (change.ReasonCode ?? "—"),
                    "Preview inclusion: " + (change.Excluded ? "Excluded by operator" : "Included"),
                });
                return;
            }

            if (_geometry.SelectedRows.Count > 0
                && _geometry.SelectedRows[0].Tag is BridgeComponentRow geometry)
            {
                _details.Text = geometry.Details;
                return;
            }

            var snapshot = _presenter.Snapshot;
            _details.Text = snapshot.BlockedReasons.Count == 0
                ? "Select a component or a change to inspect its details."
                : "Blocked reasons:" + Environment.NewLine +
                  string.Join(Environment.NewLine, snapshot.BlockedReasons);
        }

        private void ApplySettings(BridgeUiSettings settings)
        {
            _loading = true;
            try
            {
                _search.Text = settings.Search ?? string.Empty;
                SelectCombo(_side, settings.SideFilter ?? "All");
                SelectCombo(_syncFilter, settings.SyncFilter ?? "All");
                SelectCombo(_changeGroup, settings.ChangeGroupFilter ?? "All");
                _changeSearch.Text = settings.ChangeSearch ?? string.Empty;
                if (settings.SelectedTab is >= 0 and < 6)
                    _tabs.SelectedIndex = settings.SelectedTab.Value;
                if (settings.PanelWidth is > 200)
                    Width = settings.PanelWidth.Value;
                if (settings.PanelHeight is > 200)
                    Height = settings.PanelHeight.Value;
            }
            finally
            {
                _loading = false;
            }
        }

        private void SaveSettings()
        {
            if (_loading)
                return;
            var settings = _presenter.Snapshot.Settings with
            {
                Search = _search.Text,
                SideFilter = _side.SelectedItem?.ToString() ?? "All",
                SyncFilter = _syncFilter.SelectedItem?.ToString() ?? "All",
                ChangeGroupFilter = _changeGroup.SelectedItem?.ToString() ?? "All",
                ChangeSearch = _changeSearch.Text,
                SelectedTab = _tabs.SelectedIndex,
                PanelWidth = Width,
                PanelHeight = Height,
            };
            _presenter.UpdateSettings(settings);
        }

        private void OnFormClosing(object? sender, FormClosingEventArgs e)
        {
            BridgeLogger.Write("INFO", "PANEL_FORM_CLOSING", "name=" + PanelName);
            if (_presenter.Snapshot.IsBusy)
            {
                var result = MessageBox.Show(this,
                    "An operation is running. Cancel it and close the panel?" + Environment.NewLine +
                    "A cancelled synchronization may require reconciliation.",
                    Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (result != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }

                _presenter.Cancel();
            }

            SaveSettings();
        }

        private static void SelectCombo(ComboBox combo, string value)
        {
            var index = combo.Items.IndexOf(value);
            combo.SelectedIndex = index >= 0 ? index : 0;
        }

        private static string DescribeSolidWorks(BridgeSolidWorksStatus status)
        {
            if (!status.Connected)
                return "not connected" + (string.IsNullOrWhiteSpace(status.Message) ? string.Empty : " (" + status.Message + ")");
            var parts = new List<string>
            {
                string.IsNullOrWhiteSpace(status.Version) ? "unknown version" : status.Version,
                string.IsNullOrWhiteSpace(status.Build) ? string.Empty : "build " + status.Build,
                string.IsNullOrWhiteSpace(status.ActiveType) ? "no active document" : status.ActiveType,
                string.IsNullOrWhiteSpace(status.ActiveTitle) ? string.Empty : status.ActiveTitle,
            }.Where(item => !string.IsNullOrWhiteSpace(item));
            if (status.ComponentCount is not null)
                parts = parts.Append(status.ComponentCount.Value + " components");
            if (!string.IsNullOrWhiteSpace(status.Verification))
                parts = parts.Append("verification: " + status.Verification);
            return string.Join(" · ", parts);
        }

        private static string DescribeState(BridgePanelState state) => state switch
        {
            BridgePanelState.NotConnected => "Not connected",
            BridgePanelState.Ready => "Ready",
            BridgePanelState.PreviewAvailable => "Preview available",
            BridgePanelState.Synchronizing => "Synchronization in progress",
            BridgePanelState.Synchronized => "Synchronized",
            BridgePanelState.ChangesDetected => "Changes detected",
            BridgePanelState.RecoveryRequired => "Recovery required",
            BridgePanelState.Error => "Error",
            _ => state.ToString(),
        };

        private static string StageText(BridgeExecutionStageStatus status) => status switch
        {
            BridgeExecutionStageStatus.Pending => "Pending",
            BridgeExecutionStageStatus.Running => "Running",
            BridgeExecutionStageStatus.Passed => "Passed",
            BridgeExecutionStageStatus.Skipped => "Skipped",
            BridgeExecutionStageStatus.Blocked => "Blocked",
            BridgeExecutionStageStatus.Failed => "Failed",
            BridgeExecutionStageStatus.NoOp => "NoOp",
            BridgeExecutionStageStatus.Partial => "Partial",
            BridgeExecutionStageStatus.RecoveryRequired => "RecoveryRequired",
            _ => status.ToString(),
        };

        private static Color ColorFor(BridgePanelState state) => state switch
        {
            BridgePanelState.Error or BridgePanelState.RecoveryRequired => Color.Firebrick,
            BridgePanelState.ChangesDetected or BridgePanelState.Synchronizing => Color.DarkOrange,
            BridgePanelState.Synchronized => Color.ForestGreen,
            BridgePanelState.PreviewAvailable => Color.RoyalBlue,
            _ => SystemColors.ControlText,
        };

        private static DataGridView CreateGrid() => new()
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
        };

        private static DataGridViewTextBoxColumn Column(
            string name,
            string header,
            int width,
            bool sortable = false) => new()
        {
            Name = name,
            HeaderText = header,
            Width = width,
            ReadOnly = true,
            SortMode = sortable
                ? DataGridViewColumnSortMode.Automatic
                : DataGridViewColumnSortMode.NotSortable,
        };
    }

    internal sealed class BridgePanelView : ServerPanelView
    {
        public BridgePanelView(ServerPanelForm form)
            : base(form, BridgePanelForm.PanelName, BridgePanelForm.Caption)
        {
        }
    }

    /// <summary>Fallback panel shown when the real UI cannot be constructed.</summary>
    internal sealed class BridgeErrorPanelForm : ServerPanelForm
    {
        public BridgeErrorPanelForm(string message)
        {
            Text = BridgePanelForm.Caption;
            Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                Text = "ECAD-MCAD Bridge panel failed to initialize." + Environment.NewLine +
                       Environment.NewLine + message + Environment.NewLine + Environment.NewLine +
                       "See %TEMP%\\EcadMcadBridge\\logs\\bridge.log for details.",
            });
        }
    }

    /// <summary>Command access to the single panel presenter; no parallel state is created.</summary>
    internal static class BridgePanelHost
    {
        private const int AutoShowAttemptLimit = 12;

        private static BridgePanelPresenter? _presenter;
        private static Func<bool>? _shower;
        private static bool _autoShowFinished;
        private static int _autoShowAttempts;
        private static long _lastAutoShowAttempt;

        public static BridgePanelPresenter? Current => _presenter;

        public static void Attach(BridgePanelPresenter presenter) => _presenter = presenter;

        public static void SetShower(Func<bool> shower)
        {
            _shower = shower;
            _autoShowFinished = false;
            _autoShowAttempts = 0;
            _lastAutoShowAttempt = 0;
        }

        /// <summary>
        /// Shows the panel once a form that accepts it becomes current (for example the first PCB
        /// document after startup). At module load no editor form exists yet, so a single immediate
        /// attempt cannot succeed; this retries from the idle loop for a short, bounded time.
        /// </summary>
        public static void TryAutoShow()
        {
            if (_autoShowFinished || _shower is null)
                return;

            var now = Environment.TickCount64;
            if (now - _lastAutoShowAttempt < 1000)
                return;
            _lastAutoShowAttempt = now;
            _autoShowAttempts++;

            try
            {
                if (_shower())
                {
                    _autoShowFinished = true;
                    BridgeLogger.Write("INFO", "PANEL_AUTOSHOW", "name=" + BridgePanelForm.PanelName + " result=shown");
                    return;
                }
            }
            catch (Exception ex)
            {
                _autoShowFinished = true;
                BridgeLogger.Write("ERROR", "PANEL_AUTOSHOW_ERROR", ex.GetType().Name + ": " + ex.Message);
                return;
            }

            if (_autoShowAttempts >= AutoShowAttemptLimit)
            {
                _autoShowFinished = true;
                BridgeLogger.Write(
                    "INFO",
                    "PANEL_AUTOSHOW",
                    "name=" + BridgePanelForm.PanelName +
                    " result=deferred; open it from Tools > ECAD-MCAD Bridge");
            }
        }

        public static bool Show(bool notify)
        {
            try
            {
                var shower = _shower;
                if (shower is null)
                {
                    BridgeLogger.Write("ERROR", "PANEL_SHOW_UNAVAILABLE", "No panel shower is registered.");
                    if (notify)
                        DXP.Utils.ShowWarning("The Bridge panel registration is unavailable. Restart Altium Designer.",
                            BridgePanelForm.Caption);
                    return false;
                }

                var shown = shower();
                BridgeLogger.Write(shown ? "INFO" : "WARN", "PANEL_SHOW_RESULT", shown ? "shown" : "not shown");
                if (!shown && notify)
                {
                    DXP.Utils.ShowWarning(
                        "The ECAD-MCAD Bridge panel could not be shown. Open a PCB document and try again.\n" +
                        "Log: %TEMP%\\EcadMcadBridge\\logs\\bridge.log",
                        BridgePanelForm.Caption);
                }

                return shown;
            }
            catch (Exception ex)
            {
                BridgeLogger.Write("ERROR", "PANEL_SHOW_ERROR", ex.GetType().Name + ": " + ex.Message);
                if (notify)
                    DXP.Utils.ShowWarning(ex.Message, BridgePanelForm.Caption);
                return false;
            }
        }

        public static void Run(Func<BridgePanelPresenter, Task> action)
        {
            var presenter = _presenter;
            if (presenter is null)
            {
                DXP.Utils.ShowWarning("Open the ECAD-MCAD Bridge panel first.", BridgePanelForm.Caption);
                return;
            }

            _ = RunCore(action, presenter);
        }

        public static void Run(Action<BridgePanelPresenter> action)
        {
            var presenter = _presenter;
            if (presenter is null)
            {
                DXP.Utils.ShowWarning("Open the ECAD-MCAD Bridge panel first.", BridgePanelForm.Caption);
                return;
            }

            try
            {
                action(presenter);
            }
            catch (Exception ex)
            {
                DXP.Utils.ShowWarning(ex.Message, BridgePanelForm.Caption);
            }
        }

        private static async Task RunCore(
            Func<BridgePanelPresenter, Task> action,
            BridgePanelPresenter presenter)
        {
            try
            {
                await action(presenter);
            }
            catch (Exception ex)
            {
                DXP.Utils.ShowWarning(ex.Message, BridgePanelForm.Caption);
            }
        }
    }

    public partial class BridgeServerModule
    {
        private BridgePanelView? _panel;

        partial void RegisterViews(IClient client)
        {
            BridgeLogger.Write("INFO", "PANEL_REGISTER_START", "name=" + BridgePanelForm.PanelName);
            try
            {
                var settings = BridgeUiSettingsStore.Load();
                var executable = ProcessBridgeUiBackend.ResolveExecutable(settings.CliPath);
                var presenter = new BridgePanelPresenter(
                    new AltiumBridgeBoardSource(() => client.GetCurrentView()),
                    new ProcessBridgeUiBackend(executable ?? string.Empty),
                    new ShellBridgeReportLauncher(),
                    settings,
                    value => BridgeUiSettingsStore.Save(value));
                BridgePanelHost.Attach(presenter);

                ServerPanelForm form;
                try
                {
                    form = new BridgePanelForm(presenter);
                }
                catch (Exception ex)
                {
                    BridgeLogger.Write("ERROR", "PANEL_FORM_ERROR",
                        ex.GetType().Name + ": " + ex.Message);
                    form = new BridgeErrorPanelForm(ex.GetType().Name + ": " + ex.Message);
                }

                _panel = new BridgePanelView(form);
                AddServerView(_panel);
                client.AddServerView(_panel);
                BridgePanelHost.SetShower(() => ShowPanel(client));
                BridgeLogger.Write("INFO", "PANEL_REGISTERED",
                    "name=" + BridgePanelForm.PanelName + " caption=" + BridgePanelForm.Caption);

                // Best effort: at registration no editor form exists yet; the idle hook retries
                // until a PCB form accepts the panel (or gives up and leaves the menu command).
                BridgePanelHost.TryAutoShow();
            }
            catch (Exception ex)
            {
                BridgeLogger.Write("ERROR", "PANEL_REGISTER_ERROR",
                    ex.GetType().Name + ": " + ex.Message + " | " + ex.StackTrace);
                DXP.Utils.ShowWarning(
                    "ECAD-MCAD Bridge panel registration failed. See %TEMP%\\EcadMcadBridge\\logs\\bridge.log.\n" +
                    ex.Message,
                    BridgePanelForm.Caption);
            }
        }

        private static bool ShowPanel(IClient client)
        {
            try
            {
                var gui = client.GetGUIManager();
                if (gui is null)
                {
                    BridgeLogger.Write("WARN", "PANEL_GUI_UNAVAILABLE", "GetGUIManager returned null.");
                    return false;
                }

                var valid = gui.IsPanelValidInCurrentForm(BridgePanelForm.PanelName);
                BridgeLogger.Write("INFO", "PANEL_SHOW_REQUEST",
                    "name=" + BridgePanelForm.PanelName + " validInCurrentForm=" + valid);
                if (!valid)
                {
                    BridgeLogger.Write("INFO", "PANEL_NOT_APPLICABLE",
                        "name=" + BridgePanelForm.PanelName + " reason=no PCB form is current");
                    return false;
                }

                gui.SetPanelVisibleInCurrentForm(BridgePanelForm.PanelName, true);
                gui.SetPanelActiveInCurrentForm(BridgePanelForm.PanelName);
                var visible = gui.IsPanelVisibleInCurrentForm(BridgePanelForm.PanelName);
                BridgeLogger.Write(visible ? "INFO" : "WARN", "PANEL_VISIBLE",
                    "name=" + BridgePanelForm.PanelName + " visible=" + visible);
                return visible;
            }
            catch (Exception ex)
            {
                BridgeLogger.Write("ERROR", "PANEL_SHOW_EXCEPTION",
                    ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        protected override void ApplicationIdleImpl()
        {
            BridgePanelHost.TryAutoShow();
            base.ApplicationIdleImpl();
        }
    }
}
