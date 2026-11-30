using System.Drawing;
using System.IO;
using System.Windows.Forms;
using DXP;
using EcadMcadBridge.Altium.UI;

namespace CSharpPlugin
{
    /// <summary>Dockable ECAD-MCAD Bridge panel; presentation logic lives in the UI presenter.</summary>
    internal sealed class BridgePanelForm : ServerPanelForm
    {
        public const string PanelName = "EcadMcadBridgePanel";
        public const string Caption = "ECAD-MCAD Bridge";

        private readonly BridgePanelPresenter _presenter;
        private readonly Label _project = new() { AutoSize = true };
        private readonly Label _board = new() { AutoSize = true };
        private readonly Label _solidWorks = new() { AutoSize = true };
        private readonly Label _sync = new() { AutoSize = true };
        private readonly Label _status = new() { AutoSize = false, Dock = DockStyle.Fill };
        private readonly TextBox _assembly = new() { Width = 360 };
        private readonly TextBox _search = new() { Width = 150 };
        private readonly ComboBox _side = new() { Width = 90, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _syncFilter = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly DataGridView _components = CreateGrid();
        private readonly DataGridView _changes = CreateGrid();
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
        private readonly Button _synchronize = new() { Text = "Synchronize", AutoSize = true };
        private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true };
        private readonly Button _reconcile = new() { Text = "Reconcile", AutoSize = true };
        private readonly Button _report = new() { Text = "Open Report", AutoSize = true };
        private readonly Button _browseAssembly = new() { Text = "...", Width = 30 };
        private readonly ProgressBar _progress = new()
        {
            Style = ProgressBarStyle.Marquee,
            Dock = DockStyle.Fill,
            Visible = false,
        };

        private bool _initialized;

        public BridgePanelForm(BridgePanelPresenter presenter)
        {
            _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
            Text = Caption;
            BuildLayout();
            BuildColumns();
            _side.Items.AddRange(new object[] { "All", "Top", "Bottom" });
            _side.SelectedIndex = 0;
            _syncFilter.Items.AddRange(new object[]
            {
                "All", "Synchronized", "Added", "Changed", "Removed", "Placement changed",
                "Missing geometry", "Identity conflict", "Blocked", "Not synced",
            });
            _syncFilter.SelectedIndex = 0;
            WireEvents();
            _presenter.Changed += OnPresenterChanged;
            _presenter.Message += OnPresenterMessage;
            Load += async (_, _) =>
            {
                if (_initialized)
                    return;
                _initialized = true;
                await RunAsync(_presenter.InitializeAsync);
            };
            FormClosed += (_, _) =>
            {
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
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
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

            var tabs = new TabControl { Dock = DockStyle.Fill };
            var componentPage = new TabPage("Components");
            componentPage.Controls.Add(_components);
            var changePage = new TabPage("Changes");
            changePage.Controls.Add(_changes);
            var logPage = new TabPage("Operation Log");
            logPage.Controls.Add(_log);
            tabs.TabPages.Add(componentPage);
            tabs.TabPages.Add(changePage);
            tabs.TabPages.Add(logPage);
            root.Controls.Add(tabs, 0, 2);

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
            _components.Columns.Add(Column("Designator", "Designator", 90));
            _components.Columns.Add(Column("ComponentId", "Component ID", 180));
            _components.Columns.Add(Column("Footprint", "Footprint", 130));
            _components.Columns.Add(Column("Side", "Side", 55));
            _components.Columns.Add(Column("X", "X", 65));
            _components.Columns.Add(Column("Y", "Y", 65));
            _components.Columns.Add(Column("Rotation", "Rotation", 65));
            _components.Columns.Add(Column("Geometry", "Geometry", 90));
            _components.Columns.Add(Column("Occurrence", "SOLIDWORKS", 160));
            _components.Columns.Add(Column("Sync", "Sync status", 130));

            _changes.Columns.Add(Column("Group", "Group", 100));
            _changes.Columns.Add(Column("Designator", "Designator", 90));
            _changes.Columns.Add(Column("ComponentId", "Component ID", 160));
            _changes.Columns.Add(Column("CurrentOccurrence", "Current occurrence", 140));
            _changes.Columns.Add(Column("ExpectedOccurrence", "Expected occurrence", 140));
            _changes.Columns.Add(Column("CurrentGeometry", "Current geometry", 140));
            _changes.Columns.Add(Column("ExpectedGeometry", "Expected geometry", 140));
            _changes.Columns.Add(Column("CurrentTransform", "Current transform", 160));
            _changes.Columns.Add(Column("ExpectedTransform", "Expected transform", 160));
            _changes.Columns.Add(Column("Reason", "Reason", 320));

            _log.Columns.Add(Column("Time", "Time", 70));
            _log.Columns.Add(Column("Operation", "Operation", 110));
            _log.Columns.Add(Column("Component", "Component", 150));
            _log.Columns.Add(Column("Result", "Result", 90));
            _log.Columns.Add(Column("Message", "Message", 360));
            _log.Columns.Add(Column("ChangeSet", "ChangeSet", 220));
            _log.Columns.Add(Column("Recovery", "Recovery", 110));
        }

        private void WireEvents()
        {
            _refresh.Click += async (_, _) => await RunAsync(_presenter.RefreshAsync);
            _preview.Click += async (_, _) => await RunAsync(_presenter.RefreshPreviewAsync);
            _prepare.Click += async (_, _) =>
            {
                var designators = SelectedDesignators();
                if (designators.Length == 0)
                {
                    MessageBox.Show(this, "Select one or more components in the Components grid.",
                        Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                await RunAsync(() => _presenter.PrepareGeometryAsync(designators));
            };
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
            _components.SelectionChanged += (_, _) =>
            {
                _presenter.SetSelection(SelectedDesignators());
                RenderDetails();
            };
            _changes.SelectionChanged += (_, _) => RenderDetails();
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
                .GroupBy(item => item.GroupText)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => group.Key + ": " + group.Count());
            var text = "Apply the change set?" + Environment.NewLine + Environment.NewLine +
                       string.Join(Environment.NewLine, counts) +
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

        private void ApplyFilter() =>
            _presenter.SetFilter(_search.Text, _side.SelectedItem?.ToString(),
                _syncFilter.SelectedItem?.ToString());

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

            _refresh.Enabled = !snapshot.IsBusy;
            _preview.Enabled = !snapshot.IsBusy;
            _prepare.Enabled = !snapshot.IsBusy && snapshot.PreviewId is not null;
            _synchronize.Enabled = !snapshot.IsBusy && snapshot.CanSynchronize;
            _cancel.Enabled = snapshot.IsBusy;
            _reconcile.Enabled = !snapshot.IsBusy && snapshot.PreviewId is not null;
            _report.Enabled = !snapshot.IsBusy && !string.IsNullOrWhiteSpace(snapshot.LastReportPath);

            if (!_assembly.Focused
                && !string.Equals(_assembly.Text, snapshot.Settings.AssemblyPath, StringComparison.Ordinal))
            {
                _assembly.Text = snapshot.Settings.AssemblyPath ?? string.Empty;
            }

            RenderComponents(snapshot.FilteredComponents);
            RenderChanges(snapshot.Changes);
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
            }

            _components.ResumeLayout();
            foreach (DataGridViewRow row in _components.Rows)
            {
                if (row.Tag is BridgeComponentRow item && selected.Contains(item.Designator))
                    row.Selected = true;
            }
        }

        private void RenderChanges(IReadOnlyList<BridgeChangeRow> rows)
        {
            _changes.SuspendLayout();
            _changes.Rows.Clear();
            foreach (var row in rows)
            {
                var index = _changes.Rows.Add(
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
                if (row.Blocked)
                    _changes.Rows[index].DefaultCellStyle.BackColor = Color.MistyRose;
            }

            _changes.ResumeLayout();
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
                });
                return;
            }

            var snapshot = _presenter.Snapshot;
            _details.Text = snapshot.BlockedReasons.Count == 0
                ? "Select a component or a change to inspect its details."
                : "Blocked reasons:" + Environment.NewLine +
                  string.Join(Environment.NewLine, snapshot.BlockedReasons);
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

        private static DataGridViewTextBoxColumn Column(string name, string header, int width) => new()
        {
            Name = name,
            HeaderText = header,
            Width = width,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        };
    }

    internal sealed class BridgePanelView : ServerPanelView
    {
        public BridgePanelView(BridgePanelForm form)
            : base(form, BridgePanelForm.PanelName, BridgePanelForm.Caption)
        {
        }
    }

    /// <summary>Command access to the single panel presenter; no parallel state is created.</summary>
    internal static class BridgePanelHost
    {
        private static BridgePanelPresenter? _presenter;

        public static BridgePanelPresenter? Current => _presenter;

        public static void Attach(BridgePanelPresenter presenter) => _presenter = presenter;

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
            var settings = BridgeUiSettingsStore.Load();
            var executable = ProcessBridgeUiBackend.ResolveExecutable(settings.CliPath);
            var presenter = new BridgePanelPresenter(
                new AltiumBridgeBoardSource(() => client.GetCurrentView()),
                new ProcessBridgeUiBackend(executable ?? string.Empty),
                new ShellBridgeReportLauncher(),
                settings,
                value => BridgeUiSettingsStore.Save(value));
            BridgePanelHost.Attach(presenter);
            _panel = new BridgePanelView(new BridgePanelForm(presenter));
            AddServerView(_panel);
            client.AddServerView(_panel);
        }
    }
}
