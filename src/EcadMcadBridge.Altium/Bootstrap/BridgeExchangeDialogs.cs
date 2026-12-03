using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using EcadMcadBridge.Altium.UI;

namespace CSharpPlugin
{
    /// <summary>
    /// Short confirmation shown before the direct import changes anything in SOLIDWORKS.
    /// The counts come from the existing preview service; the dialog only presents them.
    /// </summary>
    internal sealed class BridgeImportConfirmationForm : Form
    {
        private BridgeImportConfirmationForm(BridgeImportConfirmation plan)
        {
            Text = "Transfer board to SOLIDWORKS";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            Width = 560;
            Height = 430;
            Padding = new Padding(14);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
            };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            layout.Controls.Add(new Label
            {
                AutoSize = true,
                Font = new Font(Font.FontFamily, 11f, FontStyle.Bold),
                Text = plan.BoardUnchanged
                    ? "The board is unchanged — revision " + plan.RevisionText + " is reused."
                    : "A new snapshot revision " + plan.RevisionText + " will be created.",
                Margin = new Padding(0, 0, 0, 6),
            }, 0, 0);

            layout.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(510, 0),
                Text = "Comment: " + (string.IsNullOrWhiteSpace(plan.RevisionComment)
                    ? "(none)"
                    : plan.RevisionComment),
                Margin = new Padding(0, 0, 0, 4),
            }, 0, 1);

            var details = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 8,
                Padding = new Padding(0, 6, 0, 6),
            };
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
            AddRow(details, 0, "Board components", plan.ComponentCount.ToString(CultureInfo.InvariantCulture));
            AddRow(details, 1, "With prepared geometry",
                plan.ComponentsWithGeometry + " of " + plan.ComponentCount);
            AddRow(details, 2, "Added to the assembly", plan.WillAdd.ToString(CultureInfo.InvariantCulture));
            AddRow(details, 3, "Updated in the assembly", plan.WillUpdate.ToString(CultureInfo.InvariantCulture));
            AddRow(details, 4, "Already up to date", plan.Unchanged.ToString(CultureInfo.InvariantCulture));
            AddRow(details, 5, "Blocked (D-024/D-026)",
                plan.Blocked.ToString(CultureInfo.InvariantCulture));
            if (plan.PlacementOnly > 0)
                AddRow(details, 6, "Placement-only differences (not applied)",
                    plan.PlacementOnly.ToString(CultureInfo.InvariantCulture));
            layout.Controls.Add(details, 0, 2);

            layout.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(510, 0),
                Text = "Assembly: " + plan.AssemblyPath,
                Margin = new Padding(0, 0, 0, 4),
            }, 0, 3);

            layout.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(510, 0),
                ForeColor = SystemColors.GrayText,
                Text = "The assembly is saved and reopened; success means the verified state after " +
                       "reopen, not merely a written STEP file.",
                Margin = new Padding(0, 0, 0, 8),
            }, 0, 4);

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
            };
            var transfer = new Button { Text = "Transfer", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            buttons.Controls.Add(transfer);
            buttons.Controls.Add(cancel);
            layout.Controls.Add(buttons, 0, 5);

            Controls.Add(layout);
            AcceptButton = transfer;
            CancelButton = cancel;
        }

        public static bool Ask(IWin32Window? owner, BridgeImportConfirmation plan)
        {
            using var dialog = new BridgeImportConfirmationForm(plan);
            return dialog.ShowDialog(owner) == DialogResult.OK;
        }

        private void AddRow(TableLayoutPanel layout, int row, string caption, string value)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = caption, AutoSize = true }, 0, row);
            layout.Controls.Add(new Label
            {
                Text = value,
                AutoSize = true,
                Font = new Font(Font, FontStyle.Bold),
            }, 1, row);
        }
    }

    /// <summary>
    /// Read-only SOLIDWORKS to Altium analysis. It deliberately offers no apply action: writing
    /// SOLIDWORKS changes into the PCB has no proven identity/coordinate contract (D-024/D-026).
    /// </summary>
    internal sealed class BridgeReverseAnalysisForm : Form
    {
        private BridgeReverseAnalysisForm(BridgeReversePreview analysis)
        {
            Text = "SOLIDWORKS → Altium analysis (read-only)";
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Width = 980;
            Height = 620;
            Padding = new Padding(14);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
            };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            layout.Controls.Add(new Label
            {
                AutoSize = true,
                Font = new Font(Font.FontFamily, 10.5f, FontStyle.Bold),
                Text = analysis.Available
                    ? "Nothing was written to Altium. This is a comparison only."
                    : "The comparison could not be completed.",
                Margin = new Padding(0, 0, 0, 4),
            }, 0, 0);

            layout.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(930, 0),
                Text = analysis.Summary + Environment.NewLine +
                       "Assembly: " + analysis.AssemblyPath + Environment.NewLine +
                       "Snapshot: " + analysis.PackageLabel + Environment.NewLine +
                       analysis.Reason,
                Margin = new Padding(0, 0, 0, 8),
            }, 0, 1);

            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoGenerateColumns = false,
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Designator", Width = 90 });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Component",
                Width = 220,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Occurrence", Width = 190 });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Change",
                Width = 230,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Current", Width = 190 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Snapshot", Width = 190 });
            foreach (var change in analysis.Changes)
            {
                grid.Rows.Add(change.Designator, change.ComponentId, change.Occurrence,
                    change.Change, change.Current, change.Baseline);
            }

            layout.Controls.Add(grid, 0, 2);

            layout.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(930, 0),
                ForeColor = SystemColors.GrayText,
                Text = "Limitations:" + Environment.NewLine + "· " +
                       string.Join(Environment.NewLine + "· ", analysis.Limitations),
                Margin = new Padding(0, 8, 0, 8),
            }, 0, 3);

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
            };
            var close = new Button
            {
                Text = "Close",
                DialogResult = DialogResult.OK,
                AutoSize = true,
            };
            buttons.Controls.Add(close);
            layout.Controls.Add(buttons, 0, 4);

            Controls.Add(layout);
            AcceptButton = close;
            CancelButton = close;
        }

        public static void ShowAnalysis(IWin32Window? owner, BridgeReversePreview analysis)
        {
            using var dialog = new BridgeReverseAnalysisForm(analysis);
            dialog.ShowDialog(owner);
        }
    }
}
