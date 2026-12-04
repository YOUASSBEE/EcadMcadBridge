using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using DXP;
using EcadMcadBridge.Altium.Adapter;
using EcadMcadBridge.Altium.Application;
using EcadMcadBridge.Altium.UI;

namespace CSharpPlugin
{
    /// <summary>
    /// Simplified exchange screen: two primary actions, the current board snapshot revision, its
    /// comment and the revision history. Technical detail lives in the confirmation/analysis dialogs.
    /// </summary>
    internal sealed class BridgePanelForm : ServerPanelForm
    {
        public const string PanelName = "EcadMcadBridgePanel";
        public const string Caption = "ECAD-MCAD Bridge";

        private readonly BridgePanelPresenter _presenter;

        private readonly Label _projectBoard = CreateHeaderLabel();
        private readonly Label _solidWorks = CreateHeaderLabel();
        private readonly Label _connection = CreateHeaderLabel();
        private readonly Label _lastExchange = CreateHeaderLabel();
        private readonly Label _runtime = new() { AutoSize = true };
        private readonly TextBox _cliPath = new() { Dock = DockStyle.Fill };
        private readonly Button _cliBrowse = new() { Text = "Browse...", AutoSize = true };
        private readonly Button _cliValidate = new() { Text = "Validate", AutoSize = true };
        private readonly Button _cliClear = new() { Text = "Clear", AutoSize = true };
        private readonly Button _snapProbe = new() { Text = "Snap probe (temp)", AutoSize = true };

        private readonly Button _importToSolidWorks = CreatePrimaryButton("Import  Altium \u2192 SOLIDWORKS");
        private readonly Button _importToAltium = CreatePrimaryButton("Import  SOLIDWORKS \u2192 Altium");
        private readonly TextBox _comment = new() { Dock = DockStyle.Fill };

        private readonly Label _revisionTitle = new() { AutoSize = true };
        private readonly Label _revisionComment = new() { AutoSize = true };
        private readonly Label _revisionDetails = new() { AutoSize = true };

        private readonly DataGridView _history = new();
        private readonly Label _historyDetails = new() { AutoSize = true };

        private readonly Label _importState = new()
        {
            AutoSize = true,
            Font = new Font(FontFamily.GenericSansSerif, 9F, FontStyle.Bold),
        };
        private readonly TextBox _status = new()
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            Height = 56,
            MinimumSize = new Size(0, 56),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = SystemColors.Control,
            TabStop = false,
        };
        private readonly ProgressBar _progress = new()
        {
            Dock = DockStyle.Fill,
            Style = ProgressBarStyle.Blocks,
        };
        private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
        private readonly Button _report = new() { Text = "Open report", AutoSize = true };
        private readonly TextBox _log = new()
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = false,
            Font = new Font(FontFamily.GenericMonospace, 8.25f),
        };

        private bool _initialized;
        private string _historySignature = string.Empty;
        private string _logSignature = string.Empty;

        public BridgePanelForm(BridgePanelPresenter presenter)
        {
            _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
            Text = Caption;
            BuildLayout();
            BridgeLogger.Write("INFO", "PANEL_FORM_CREATED", "name=" + PanelName);

            _presenter.Changed += OnPresenterChanged;
            _presenter.Message += OnPresenterMessage;
            Load += async (_, _) =>
            {
                BridgeLogger.Write("INFO", "PANEL_FORM_LOAD", "name=" + PanelName);
                Render(_presenter.Snapshot);
                if (_initialized)
                    return;
                _initialized = true;
                await RunAsync(_presenter.InitializeAsync);
            };
            FormClosing += OnFormClosing;
            VisibleChanged += (_, _) =>
                BridgeLogger.Write("INFO", "PANEL_VISIBILITY",
                    "name=" + PanelName + " visible=" + Visible);
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 10,
                Padding = new Padding(10),
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 40f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 22f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var header = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                AutoSize = true,
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            var headerTop = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            headerTop.Controls.AddRange(new Control[] { _projectBoard, _connection, _lastExchange });
            var headerBottom = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            headerBottom.Controls.Add(_solidWorks);
            header.Controls.Add(headerTop, 0, 0);
            header.Controls.Add(headerBottom, 0, 1);
            root.Controls.Add(header, 0, 0);

            var actions = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Height = 66,
                Margin = new Padding(0, 8, 0, 8),
            };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _importToSolidWorks.Margin = new Padding(0, 0, 4, 0);
            _importToAltium.Margin = new Padding(4, 0, 0, 0);
            _importToSolidWorks.Click += OnImportToSolidWorks;
            _importToAltium.Click += OnImportToAltium;
            actions.Controls.Add(_importToSolidWorks, 0, 0);
            actions.Controls.Add(_importToAltium, 1, 0);
            root.Controls.Add(actions, 0, 1);

            var runtimeGroup = new GroupBox
            {
                Text = "Runtime dependencies",
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 6),
            };
            _runtime.Margin = new Padding(0, 4, 0, 0);
            runtimeGroup.Controls.Add(_runtime);
            root.Controls.Add(runtimeGroup, 0, 2);

            var cliRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 6,
                RowCount = 1,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6),
            };
            cliRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            cliRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            cliRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            cliRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            cliRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            cliRow.Controls.Add(new Label
            {
                Text = "Bridge CLI executable:",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 6, 8, 0),
            }, 0, 0);
            _cliPath.Margin = new Padding(0, 3, 4, 0);
            cliRow.Controls.Add(_cliPath, 1, 0);
            _cliBrowse.Margin = new Padding(2, 2, 0, 0);
            _cliValidate.Margin = new Padding(2, 2, 0, 0);
            _cliClear.Margin = new Padding(2, 2, 0, 0);
            _cliBrowse.Click += OnBrowseCli;
            _cliValidate.Click += OnValidateCli;
            _cliClear.Click += OnClearCli;
            cliRow.Controls.Add(_cliBrowse, 2, 0);
            cliRow.Controls.Add(_cliValidate, 3, 0);
            cliRow.Controls.Add(_cliClear, 4, 0);
            _snapProbe.Click += OnSnapProbe;
            cliRow.Controls.Add(_snapProbe, 5, 0);
            cliRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            root.Controls.Add(cliRow, 0, 3);

            var commentRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6),
            };
            commentRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            commentRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            commentRow.Controls.Add(new Label
            {
                Text = "Comment for the new snapshot:",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 6, 8, 0),
            }, 0, 0);
            _comment.Leave += (_, _) => _presenter.UpdateSnapshotComment(_comment.Text);
            commentRow.Controls.Add(_comment, 1, 0);
            root.Controls.Add(commentRow, 0, 4);

            var revision = new GroupBox
            {
                Text = "Current board snapshot",
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 6),
            };
            var revisionLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                AutoSize = true,
            };
            _revisionTitle.Font = new Font(Font, FontStyle.Bold);
            _revisionComment.MaximumSize = new Size(900, 0);
            _revisionDetails.ForeColor = SystemColors.GrayText;
            revisionLayout.Controls.Add(_revisionTitle, 0, 0);
            revisionLayout.Controls.Add(_revisionComment, 0, 1);
            revisionLayout.Controls.Add(_revisionDetails, 0, 2);
            revision.Controls.Add(revisionLayout);
            root.Controls.Add(revision, 0, 5);

            var historyGroup = new GroupBox
            {
                Text = "Revision history (old revisions are never rewritten)",
                Dock = DockStyle.Fill,
                Padding = new Padding(8, 6, 8, 6),
                Margin = new Padding(0, 0, 0, 6),
            };
            var historyLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
            };
            historyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            historyLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            BuildHistoryColumns();
            _history.SelectionChanged += (_, _) => RenderHistorySelection();
            _historyDetails.ForeColor = SystemColors.GrayText;
            _historyDetails.Margin = new Padding(0, 4, 0, 0);
            historyLayout.Controls.Add(_history, 0, 0);
            historyLayout.Controls.Add(_historyDetails, 0, 1);
            historyGroup.Controls.Add(historyLayout);
            root.Controls.Add(historyGroup, 0, 6);

            var progressRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 3,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6),
            };
            progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160f));
            progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            progressRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            progressRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 60f));
            progressRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            progressRow.Controls.Add(_importState, 0, 0);
            progressRow.SetColumnSpan(_importState, 4);
            progressRow.Controls.Add(_status, 0, 1);
            progressRow.SetColumnSpan(_status, 4);
            _progress.Height = 16;
            _progress.Margin = new Padding(0, 4, 6, 0);
            progressRow.Controls.Add(_progress, 0, 2);
            _cancel.Click += (_, _) => _presenter.Cancel();
            _report.Click += (_, _) => _presenter.OpenReport();
            progressRow.Controls.Add(_cancel, 2, 2);
            progressRow.Controls.Add(_report, 3, 2);
            root.Controls.Add(progressRow, 0, 7);

            var logGroup = new GroupBox
            {
                Text = "Operation log",
                Dock = DockStyle.Fill,
                Padding = new Padding(8, 6, 8, 6),
            };
            logGroup.Controls.Add(_log);
            root.Controls.Add(logGroup, 0, 8);

            root.Controls.Add(new Label
            {
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
                Text = "Altium \u2192 SOLIDWORKS transfers verified geometry. SOLIDWORKS \u2192 Altium " +
                       "is a read-only analysis; the PCB is never modified.",
            }, 0, 9);

            Controls.Add(root);
        }

        private void BuildHistoryColumns()
        {
            _history.Dock = DockStyle.Fill;
            _history.ReadOnly = true;
            _history.AllowUserToAddRows = false;
            _history.AllowUserToDeleteRows = false;
            _history.AllowUserToResizeRows = false;
            _history.RowHeadersVisible = false;
            _history.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _history.MultiSelect = false;
            _history.AutoGenerateColumns = false;
            _history.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Revision",
                HeaderText = "Rev",
                Width = 52,
            });
            _history.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Date",
                HeaderText = "Date",
                Width = 130,
            });
            _history.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Comment",
                HeaderText = "Comment",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            });
            _history.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Components",
                HeaderText = "Components",
                Width = 90,
            });
            _history.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Status",
                HeaderText = "Export",
                Width = 90,
            });
        }

        private async void OnImportToSolidWorks(object? sender, EventArgs e)
        {
            var correlation = BridgeImportDiagnostics.NewCorrelationId();
            BridgeImportDiagnostics.Write(
                BridgeImportDiagnostics.Clicked,
                correlation,
                "clicked",
                "button pressed");
            try
            {
                _presenter.UpdateSnapshotComment(_comment.Text);
                await _presenter.ImportToSolidWorksAsync(
                    _comment.Text,
                    ShowConfirmation,
                    correlation);
            }
            catch (Exception ex)
            {
                BridgeLogger.Write(
                    "ERROR",
                    "PANEL_OPERATION_ERROR",
                    ex.GetType().Name + ": " + ex.Message);
                _presenter.ReportImportUiException(correlation, ex);
            }
        }

        private bool ShowConfirmation(BridgeImportConfirmation plan) =>
            BridgeImportConfirmationForm.Ask(this, plan);

        private async void OnImportToAltium(object? sender, EventArgs e)
        {
            await RunAsync(_presenter.AnalyzeReverseImportAsync);
            var analysis = _presenter.Snapshot.ReversePreview;
            if (analysis is not null)
                BridgeReverseAnalysisForm.ShowAnalysis(this, analysis);
        }

        private async void OnBrowseCli(object? sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Select the Bridge CLI executable",
                Filter = "Bridge CLI (*.exe)|*.exe",
                CheckFileExists = true,
                Multiselect = false,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            _cliPath.Text = dialog.FileName;
            _presenter.UpdateCliPath(dialog.FileName);
            await RunAsync(_presenter.ValidateCliAsync);
        }

        private async void OnValidateCli(object? sender, EventArgs e)
        {
            _presenter.UpdateCliPath(_cliPath.Text);
            await RunAsync(_presenter.ValidateCliAsync);
        }

        private async void OnClearCli(object? sender, EventArgs e)
        {
            _cliPath.Text = string.Empty;
            _presenter.UpdateCliPath(null);
            await RunAsync(_presenter.ValidateCliAsync);
        }

        private void OnSnapProbe(object? sender, EventArgs e)
        {
            try
            {
                var path = SnapProbe.Run();
                BridgeLogger.Write("INFO", "SNAP_PROBE_COMPLETED", "path=" + path);
                MessageBox.Show(
                    this,
                    "SnapPoint diagnostic written:" + Environment.NewLine + path,
                    Caption,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                BridgeLogger.Write("ERROR", "SNAP_PROBE_FAILED", ex.GetType().Name + ": " + ex.Message);
                MessageBox.Show(
                    this,
                    "SnapPoint diagnostic failed: " + ex.GetType().Name + ": " + ex.Message,
                    Caption,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private async Task RunAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                BridgeLogger.Write("ERROR", "PANEL_OPERATION_ERROR", ex.GetType().Name + ": " + ex.Message);
                _presenter.ReportOperationError(action.Method.Name, ex);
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
                BeginInvoke(new Action(() => _status.Text = message));
                return;
            }

            _status.Text = message;
        }

        private void Render(BridgePanelSnapshot snapshot)
        {
            var available = Math.Max(220, ClientSize.Width - 56);
            foreach (var label in new[] { _revisionTitle, _revisionComment, _revisionDetails, _historyDetails })
                label.MaximumSize = new Size(available, 0);

            _projectBoard.Text = "Project: " + OrDash(snapshot.ProjectName) +
                                 "   |   Board: " + OrDash(Path.GetFileName(snapshot.BoardPath));
            var cli = snapshot.Cli ?? BridgeCliStatus.Unknown;
            _solidWorks.Text = SolidWorksHeader(snapshot.SolidWorks);
            _runtime.Text = "Add-in: loaded   |   CLI: " + CliText(cli) +
                            "   |   SOLIDWORKS: " + SolidWorksStateText(snapshot.SolidWorks) +
                            "   |   Bridge: " + ReadinessText(snapshot.Readiness);
            _runtime.MaximumSize = new Size(available, 0);
            _connection.Text = "   |   Status: " + StateText(snapshot.State);
            _lastExchange.Text = string.IsNullOrWhiteSpace(snapshot.LastExchangeStatus)
                ? "   |   Last exchange: none"
                : "   |   " + snapshot.LastExchangeStatus;

            var import = snapshot.ImportStatus ?? BridgeImportUiStatus.Ready;
            _importToSolidWorks.Enabled = !snapshot.IsBusy;
            _importToAltium.Enabled = !snapshot.IsBusy;
            _importToSolidWorks.Text = import.State == BridgeImportUiState.Importing
                ? "Importing..."
                : "Import  Altium \u2192 SOLIDWORKS";
            _cancel.Enabled = snapshot.IsBusy;
            _cliPath.Enabled = !snapshot.IsBusy;
            _cliBrowse.Enabled = !snapshot.IsBusy;
            _cliValidate.Enabled = !snapshot.IsBusy;
            _cliClear.Enabled = !snapshot.IsBusy;
            var configuredCli = snapshot.Settings.CliPath ?? string.Empty;
            if (!_cliPath.Focused && !string.Equals(_cliPath.Text, configuredCli, StringComparison.Ordinal))
                _cliPath.Text = configuredCli;
            _progress.Style = snapshot.IsBusy ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
            _progress.MarqueeAnimationSpeed = snapshot.IsBusy ? 30 : 0;
            _importState.Text = "Import: " + ImportStateText(import.State);
            _importState.ForeColor = ImportStateColor(import.State);
            var statusText = import.State != BridgeImportUiState.Ready || import.IsTerminal
                ? import.Message
                : snapshot.StatusMessage;
            if (snapshot.IsBusy && !string.IsNullOrWhiteSpace(snapshot.ProgressText))
                statusText = snapshot.ProgressText;
            if (import.IsTerminal && !string.IsNullOrWhiteSpace(import.DiagnosticId))
                statusText += Environment.NewLine + "Diagnostic ID: " + import.DiagnosticId;
            _status.Text = statusText;

            var comment = snapshot.Settings.SnapshotComment ?? string.Empty;
            if (!_comment.Focused && !string.Equals(_comment.Text, comment, StringComparison.Ordinal))
                _comment.Text = comment;

            RenderRevision(snapshot);
            RenderHistory(snapshot);
            RenderLog(snapshot);
        }

        private void RenderRevision(BridgePanelSnapshot snapshot)
        {
            var revision = snapshot.CurrentRevision;
            if (revision is null)
            {
                _revisionTitle.Text = "No snapshot yet";
                _revisionComment.Text = "Run Import Altium \u2192 SOLIDWORKS to create revision 1.";
                _revisionDetails.Text = string.Empty;
                return;
            }

            _revisionTitle.Text = revision.RevisionText + "  ·  " + revision.CreatedText +
                                  "  ·  " + revision.ComponentsText + "  ·  " + revision.GeometryText;
            _revisionComment.Text = "Comment: " + revision.CommentText;
            _revisionDetails.Text = "Export: " + OrDash(revision.ExportStatus) +
                                    "   ·   Snapshot id: " + revision.SnapshotId;
        }

        private void RenderHistory(BridgePanelSnapshot snapshot)
        {
            var revisions = snapshot.Revisions ?? Array.Empty<BridgeRevisionView>();
            var signature = string.Join("|", revisions.Select(item => item.Revision + ":" + item.SnapshotId));
            if (!string.Equals(signature, _historySignature, StringComparison.Ordinal))
            {
                var selected = SelectedRevisionNumber();
                _history.Rows.Clear();
                foreach (var revision in revisions)
                {
                    _history.Rows.Add(
                        revision.Revision.ToString(CultureInfo.InvariantCulture),
                        revision.CreatedText,
                        revision.CommentText,
                        revision.ComponentCount.ToString(CultureInfo.InvariantCulture),
                        OrDash(revision.ExportStatus));
                }

                _historySignature = signature;
                if (selected is not null)
                    SelectRevision(selected.Value);
                if (_history.Rows.Count > 0 && _history.SelectedRows.Count == 0)
                    _history.Rows[0].Selected = true;
            }

            RenderHistorySelection();
        }

        private void RenderHistorySelection()
        {
            var revisions = _presenter.Snapshot.Revisions ?? Array.Empty<BridgeRevisionView>();
            var number = SelectedRevisionNumber();
            var revision = number is null
                ? revisions.FirstOrDefault()
                : revisions.FirstOrDefault(item => item.Revision == number.Value);
            if (revision is null)
            {
                _historyDetails.Text = "No revisions yet.";
                return;
            }

            _historyDetails.Text = revision.RevisionText + "  ·  " + revision.CreatedText +
                                   "  ·  " + revision.GeometryText +
                                   "  ·  package " + ShortId(revision.PackageId);
        }

        private int? SelectedRevisionNumber()
        {
            if (_history.SelectedRows.Count == 0)
                return null;
            var text = _history.SelectedRows[0].Cells[0].Value?.ToString();
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
        }

        private void SelectRevision(int revision)
        {
            foreach (DataGridViewRow row in _history.Rows)
            {
                if (string.Equals(row.Cells[0].Value?.ToString(),
                        revision.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
                {
                    row.Selected = true;
                    return;
                }
            }
        }

        private void RenderLog(BridgePanelSnapshot snapshot)
        {
            var lines = snapshot.Log
                .Take(40)
                .Select(item => item.TimeText + "  " + item.Operation + "  " + item.Result + "  " +
                                item.Message)
                .ToArray();
            var text = string.Join(Environment.NewLine, lines);
            if (string.Equals(text, _logSignature, StringComparison.Ordinal))
                return;
            _logSignature = text;
            _log.Text = text;
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }

        private void OnFormClosing(object? sender, FormClosingEventArgs e)
        {
            BridgeLogger.Write("INFO", "PANEL_FORM_CLOSING", "name=" + PanelName);
            _presenter.UpdateSnapshotComment(_comment.Text);
            var size = _presenter.Snapshot.Settings with
            {
                PanelWidth = Width,
                PanelHeight = Height,
            };
            _presenter.UpdateSettings(size);
            if (_presenter.Snapshot.IsBusy)
            {
                var result = MessageBox.Show(this,
                    "A board transfer is still running. Cancel it and close the panel?",
                    Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (result != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }

                _presenter.Cancel();
            }

            _presenter.Changed -= OnPresenterChanged;
            _presenter.Message -= OnPresenterMessage;
        }

        private static Label CreateHeaderLabel() => new()
        {
            AutoSize = true,
            Margin = new Padding(0, 0, 10, 0),
        };

        private static Button CreatePrimaryButton(string text) => new()
        {
            Text = text,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            Height = 56,
        };

        private static string OrDash(string? value) =>
            string.IsNullOrWhiteSpace(value) ? "—" : value;

        private static string ShortId(string? value) =>
            string.IsNullOrWhiteSpace(value) ? "—" : value[..Math.Min(8, value.Length)];

        private static string SolidWorksHeader(BridgeSolidWorksStatus status) =>
            status.Checked
                ? status.Connected
                    ? "SOLIDWORKS: " + OrDash(status.Version) + "  ·  " + OrDash(status.ActiveTitle) +
                      (string.Equals(status.ActiveType, "assembly", StringComparison.OrdinalIgnoreCase)
                          ? " (assembly)"
                          : string.Empty)
                    : "SOLIDWORKS: not connected"
                : "SOLIDWORKS: unknown (not checked)";

        private static string SolidWorksStateText(BridgeSolidWorksStatus status) =>
            !status.Checked
                ? "unknown (not checked)"
                : status.Connected
                    ? "connected " + OrDash(status.Version)
                    : "not connected";

        private static string CliText(BridgeCliStatus status) => status.State switch
        {
            BridgeCliState.Available => "available " + OrDash(status.Version) + " (" + status.SourceText + ")",
            BridgeCliState.Missing => "missing",
            BridgeCliState.InvalidConfiguration => "invalid configured path",
            BridgeCliState.Incompatible => "incompatible",
            BridgeCliState.InvalidManifest => "invalid installation manifest",
            _ => "unknown",
        };

        private static string ReadinessText(BridgeReadiness readiness) => readiness switch
        {
            BridgeReadiness.Ready => "ready",
            BridgeReadiness.Busy => "busy",
            _ => "blocked",
        };

        private static string StateText(BridgePanelState state) => state switch
        {
            BridgePanelState.NotConnected => "not connected",
            BridgePanelState.Ready => "ready",
            BridgePanelState.PreviewAvailable => "preview ready",
            BridgePanelState.Synchronizing => "transferring",
            BridgePanelState.Synchronized => "verified",
            BridgePanelState.ChangesDetected => "changes detected",
            BridgePanelState.RecoveryRequired => "recovery required",
            _ => "error",
        };

        private static string ImportStateText(BridgeImportUiState state) => state switch
        {
            BridgeImportUiState.Ready => "Ready",
            BridgeImportUiState.Validating => "Validating...",
            BridgeImportUiState.Importing => "Importing...",
            BridgeImportUiState.Completed => "Completed",
            BridgeImportUiState.Failed => "Failed",
            BridgeImportUiState.Cancelled => "Cancelled",
            _ => "Blocked",
        };

        private static Color ImportStateColor(BridgeImportUiState state) => state switch
        {
            BridgeImportUiState.Completed => Color.DarkGreen,
            BridgeImportUiState.Failed or BridgeImportUiState.Blocked => Color.Firebrick,
            BridgeImportUiState.Validating or BridgeImportUiState.Importing => Color.DarkOrange,
            _ => SystemColors.ControlText,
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
                var cliResolver = new BridgeCliResolver();
                var cli = cliResolver.Resolve(settings);
                BridgeLogger.Write(
                    cli.Available ? "INFO" : "WARN",
                    "CLI_DISCOVERY",
                    "state=" + cli.State + " source=" + cli.SourceText +
                    " version=" + (cli.Version ?? "unknown") +
                    " path=" + (cli.ExecutablePath ?? "none") +
                    " message=" + cli.Message);
                var presenter = new BridgePanelPresenter(
                    new AltiumBridgeBoardSource(() => client.GetCurrentView()),
                    new ProcessBridgeUiBackend(string.Empty),
                    new ShellBridgeReportLauncher(),
                    settings,
                    value => BridgeUiSettingsStore.Save(value),
                    backendFactory: new ProcessBridgeUiBackendFactory(),
                    cliResolver: cliResolver);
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
