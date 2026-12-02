using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Lain {
    [System.ComponentModel.DesignerCategory("Code")]
    internal sealed class BrowserImportPreviewForm : Form {
        private enum PreviewFilter { Issues, Duplicates, Invalid }

        private readonly List<Font> _ownedFonts = new List<Font>();
        private readonly BrowserAccountCsvDocument _document;
        private readonly VaultKey _key;
        private readonly IList<LainAccount> _accounts;
        private readonly FluentGrid _previewGrid = new FluentGrid();
        private readonly FluentLabel _totalValue = new FluentLabel();
        private readonly FluentLabel _readyValue = new FluentLabel();
        private readonly FluentLabel _duplicateValue = new FluentLabel();
        private readonly FluentLabel _invalidValue = new FluentLabel();
        private readonly FluentLabel _previewStatus = new FluentLabel();
        private readonly Panel _emptyStatePanel = new Panel();
        private readonly IconLabel _emptyStateIcon = new IconLabel();
        private readonly FluentLabel _emptyStateTitle = new FluentLabel();
        private readonly FluentLabel _emptyStateDescription = new FluentLabel();
        private readonly ModernButton _issuesFilterButton = new ModernButton();
        private readonly ModernButton _duplicatesFilterButton = new ModernButton();
        private readonly ModernButton _invalidFilterButton = new ModernButton();
        private readonly ModernButton _cancelButton = new ModernButton();
        private readonly ModernButton _importButton = new ModernButton();

        private BrowserAccountPreviewResult _preview;
        private BrowserAccountColumnMap _selectedMap;
        private PreviewFilter _activeFilter = PreviewFilter.Issues;

        internal BrowserAccountColumnMap SelectedMap
        {
            get { return _selectedMap == null ? null : _selectedMap.Copy(); }
        }

        internal BrowserImportPreviewForm(BrowserAccountCsvDocument document, VaultKey key, IList<LainAccount> accounts)
        {
            if (document == null) throw new ArgumentNullException("document");
            if (key == null) throw new ArgumentNullException("key");
            if (accounts == null) throw new ArgumentNullException("accounts");

            _document = document;
            _key = key;
            _accounts = accounts;

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoSize = false;
            ClientSize = new Size(1000, 700);
            MinimumSize = new Size(860, 600);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            ShowIcon = false;
            Text = "Import browser accounts";
            AccessibleName = "Browser account import preview";
            AccessibleDescription = "Review duplicate and invalid browser import rows before importing ready accounts.";

            _selectedMap = BrowserAccountImporter.SuggestColumnMap(document.Headers);
            BuildLayout();
            HookEvents();
            Options.ApplyTheme(this);
            Fluent.StyleDialog(this);
            RefreshPreview();
            FormClosed += (s, e) => ClearPreviewData();
        }

        private int Scale(int value)
        {
            return Fluent.Scale(this, value);
        }

        private void BuildLayout()
        {
            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(Scale(22)),
                BackColor = Fluent.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(54)));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(68)));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(62)));

            Control heading = BuildHeading();
            heading.Margin = new Padding(0, 0, 0, Scale(8));
            Control summary = BuildSummary();
            summary.Margin = new Padding(0, 0, 0, Scale(10));
            Control content = BuildContentCard();
            content.Margin = new Padding(0, 0, 0, Scale(8));

            root.Controls.Add(heading, 0, 0);
            root.Controls.Add(summary, 0, 1);
            root.Controls.Add(content, 0, 2);
            root.Controls.Add(BuildFooter(), 0, 3);

            Controls.Add(root);
            AcceptButton = _importButton;
            CancelButton = _cancelButton;
            ActiveControl = _issuesFilterButton;
        }

        private Control BuildHeading()
        {
            TableLayoutPanel heading = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                BackColor = Fluent.Background,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(42)));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            heading.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(28)));
            heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            IconLabel icon = new IconLabel
            {
                Glyph = Fluent.Glyphs.Download,
                Fallback = "↓",
                IconSize = 19F,
                Active = true,
                GlyphColor = Fluent.Accent,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, Scale(4), 0),
                AccessibleName = "Import"
            };
            FluentLabel title = new FluentLabel
            {
                AutoSize = false,
                Text = "Import browser accounts",
                Font = OwnFont(Fluent.Display(16F)),
                ForeColor = Fluent.Text,
                TextAlign = ContentAlignment.MiddleLeft,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                AccessibleRole = AccessibleRole.StaticText
            };
            FluentLabel subtitle = new FluentLabel
            {
                AutoSize = false,
                Text = "Review the import, resolve skipped rows, then add the ready accounts to your vault.",
                Font = OwnFont(Fluent.Ui(9F)),
                ForeColor = Fluent.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty
            };

            heading.Controls.Add(icon, 0, 0);
            heading.SetRowSpan(icon, 2);
            heading.Controls.Add(title, 1, 0);
            heading.Controls.Add(subtitle, 1, 1);
            return heading;
        }

        private Control BuildSummary()
        {
            TableLayoutPanel summary = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 7,
                RowCount = 1,
                BackColor = Fluent.Background,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            for (int i = 0; i < 4; i++)
            {
                summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
                if (i < 3) summary.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(10)));
            }
            summary.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            summary.Controls.Add(CreateMetricCard("Rows", _totalValue, Fluent.Text), 0, 0);
            summary.Controls.Add(CreateMetricCard("Ready", _readyValue, Fluent.Success), 2, 0);
            summary.Controls.Add(CreateMetricCard("Duplicates", _duplicateValue, Fluent.Caution), 4, 0);
            summary.Controls.Add(CreateMetricCard("Invalid", _invalidValue, Fluent.Warning), 6, 0);
            return summary;
        }

        private Control CreateMetricCard(string caption, FluentLabel value, Color valueColor)
        {
            Card card = new Card
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = new Padding(Scale(8), Scale(2), Scale(8), Scale(2)),
                BackColor = Fluent.Surface,
                BorderColor = Fluent.Border
            };

            TableLayoutPanel content = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                BackColor = Fluent.Surface
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 56F));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 44F));

            value.AutoSize = false;
            value.Text = "0";
            value.Dock = DockStyle.Fill;
            value.Margin = Padding.Empty;
            value.Padding = Padding.Empty;
            value.TextAlign = ContentAlignment.MiddleCenter;
            value.Font = OwnFont(Fluent.Display(13F));
            value.ForeColor = valueColor;
            value.AccessibleName = caption + " count";

            FluentLabel label = new FluentLabel
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                Text = caption,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = OwnFont(Fluent.Ui(9F)),
                ForeColor = Fluent.TextSecondary,
                AccessibleName = caption
            };

            content.Controls.Add(value, 0, 0);
            content.Controls.Add(label, 0, 1);
            card.Controls.Add(content);
            return card;
        }

        private Control BuildContentCard()
        {
            Card card = new Card
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = new Padding(Scale(12)),
                BackColor = Fluent.Surface,
                BorderColor = Fluent.Border
            };

            TableLayoutPanel layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Fluent.Surface,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(38)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(24)));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            TableLayoutPanel header = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Fluent.Surface,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            FluentLabel title = new FluentLabel
            {
                AutoSize = false,
                Text = "Import issues",
                Font = OwnFont(Fluent.UiSemibold(10.5F)),
                ForeColor = Fluent.Text,
                TextAlign = ContentAlignment.MiddleLeft,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                AccessibleRole = AccessibleRole.StaticText
            };

            FlowLayoutPanel filters = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Right,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                BackColor = Fluent.Surface,
                AccessibleName = "Import issue filters"
            };

            ConfigureFilterButton(_issuesFilterButton, "All issues", "Show duplicate and invalid rows", PreviewFilter.Issues, 0, 96);
            ConfigureFilterButton(_duplicatesFilterButton, "Duplicates", "Show duplicate rows only", PreviewFilter.Duplicates, 1, 104);
            ConfigureFilterButton(_invalidFilterButton, "Invalid", "Show invalid rows only", PreviewFilter.Invalid, 2, 78);

            filters.Controls.Add(_issuesFilterButton);
            filters.Controls.Add(_duplicatesFilterButton);
            filters.Controls.Add(_invalidFilterButton);
            header.Controls.Add(title, 0, 0);
            header.Controls.Add(filters, 1, 0);

            _previewStatus.AutoSize = false;
            _previewStatus.Dock = DockStyle.Fill;
            _previewStatus.Font = OwnFont(Fluent.Ui(8.5F));
            _previewStatus.ForeColor = Fluent.TextSecondary;
            _previewStatus.TextAlign = ContentAlignment.MiddleLeft;
            _previewStatus.Margin = new Padding(0, 0, 0, Scale(4));
            _previewStatus.Padding = new Padding(Scale(1), 0, 0, 0);
            _previewStatus.AccessibleName = "Import issue preview status";

            ConfigurePreviewGrid();
            Panel previewHost = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                BackColor = Fluent.Surface
            };
            _previewGrid.Dock = DockStyle.Fill;
            previewHost.Controls.Add(_previewGrid);
            previewHost.Controls.Add(BuildEmptyStatePanel());
            _emptyStatePanel.Visible = false;

            layout.Controls.Add(header, 0, 0);
            layout.Controls.Add(_previewStatus, 0, 1);
            layout.Controls.Add(previewHost, 0, 2);
            card.Controls.Add(layout);
            return card;
        }

        private void ConfigureFilterButton(ModernButton button, string text, string accessibleName, PreviewFilter filter, int tabIndex, int width)
        {
            button.Text = text;
            button.Size = new Size(Scale(width), Scale(30));
            button.Margin = new Padding(0, 0, Scale(6), 0);
            button.Padding = new Padding(Scale(8), 0, Scale(8), 0);
            button.Font = OwnFont(Fluent.Ui(8.5F));
            button.Radius = 6;
            button.Variant = _activeFilter == filter ? ButtonVariant.Secondary : ButtonVariant.Subtle;
            button.AccessibleName = accessibleName;
            button.TabIndex = tabIndex;
            button.Click += (s, e) =>
            {
                _activeFilter = filter;
                UpdateFilterButtons();
                RenderPreviewRows();
            };
        }

        private void UpdateFilterButtons()
        {
            _issuesFilterButton.Variant = _activeFilter == PreviewFilter.Issues ? ButtonVariant.Secondary : ButtonVariant.Subtle;
            _duplicatesFilterButton.Variant = _activeFilter == PreviewFilter.Duplicates ? ButtonVariant.Secondary : ButtonVariant.Subtle;
            _invalidFilterButton.Variant = _activeFilter == PreviewFilter.Invalid ? ButtonVariant.Secondary : ButtonVariant.Subtle;
        }

        private Control BuildEmptyStatePanel()
        {
            _emptyStatePanel.Dock = DockStyle.Fill;
            _emptyStatePanel.Margin = Padding.Empty;
            _emptyStatePanel.Padding = Padding.Empty;
            _emptyStatePanel.BackColor = Fluent.Surface;
            _emptyStatePanel.AccessibleName = "Import validation result";

            TableLayoutPanel content = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                BackColor = Fluent.Surface,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(48)));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(30)));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(44)));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            _emptyStateIcon.Glyph = Fluent.Glyphs.Checkmark;
            _emptyStateIcon.Fallback = "\u2713";
            _emptyStateIcon.IconSize = 28F;
            _emptyStateIcon.GlyphColor = Fluent.Success;
            _emptyStateIcon.Active = true;
            _emptyStateIcon.Dock = DockStyle.Fill;
            _emptyStateIcon.Margin = Padding.Empty;
            _emptyStateIcon.BackColor = Fluent.Surface;
            _emptyStateIcon.AccessibleName = "Validation successful";

            _emptyStateTitle.AutoSize = false;
            _emptyStateTitle.Dock = DockStyle.Fill;
            _emptyStateTitle.Margin = Padding.Empty;
            _emptyStateTitle.Font = OwnFont(Fluent.UiSemibold(10.5F));
            _emptyStateTitle.ForeColor = Fluent.Success;
            _emptyStateTitle.TextAlign = ContentAlignment.MiddleCenter;

            _emptyStateDescription.AutoSize = false;
            _emptyStateDescription.Dock = DockStyle.Fill;
            _emptyStateDescription.Margin = Padding.Empty;
            _emptyStateDescription.Font = OwnFont(Fluent.Ui(9F));
            _emptyStateDescription.ForeColor = Fluent.TextSecondary;
            _emptyStateDescription.TextAlign = ContentAlignment.TopCenter;

            content.Controls.Add(_emptyStateIcon, 0, 1);
            content.Controls.Add(_emptyStateTitle, 0, 2);
            content.Controls.Add(_emptyStateDescription, 0, 3);
            _emptyStatePanel.Controls.Add(content);
            return _emptyStatePanel;
        }

        private void ShowEmptyState(string glyph, Color color, string title, string description)
        {
            _emptyStateIcon.Glyph = glyph;
            _emptyStateIcon.GlyphColor = color;
            _emptyStateIcon.ForeColor = color;
            _emptyStateIcon.AccessibleName = title;
            _emptyStateTitle.Text = title;
            _emptyStateTitle.AccessibleName = title;
            _emptyStateTitle.ForeColor = color;
            _emptyStateDescription.Text = description;
            _emptyStateDescription.AccessibleName = description;
            _emptyStateDescription.AccessibleDescription = description;
            _emptyStatePanel.Visible = true;
            _emptyStatePanel.BringToFront();
            _previewGrid.Visible = false;
        }

        private Control BuildFooter()
        {
            FooterPanel footer = new FooterPanel
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = new Padding(0, Scale(7), 0, 0),
                BackColor = Fluent.Background
            };

            TableLayoutPanel content = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Fluent.Background,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(292)));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            FluentLabel privacy = new FluentLabel
            {
                AutoSize = false,
                Text = "Passwords are never displayed in this preview. Delete the exported CSV after importing.",
                Font = OwnFont(Fluent.Ui(8.5F)),
                ForeColor = Fluent.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = new Padding(0, 0, Scale(12), 0),
                AccessibleName = "CSV privacy reminder"
            };

            FlowLayoutPanel buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = Padding.Empty,
                Padding = new Padding(0, Scale(3), 0, 0),
                BackColor = Fluent.Background,
                Width = Scale(288),
                Height = Scale(40)
            };

            _cancelButton.Text = "Cancel";
            _cancelButton.Size = new Size(Scale(88), Scale(36));
            _cancelButton.Margin = new Padding(0, 0, Scale(8), 0);
            _cancelButton.Variant = ButtonVariant.Secondary;
            _cancelButton.Font = OwnFont(Fluent.Ui(9F));
            _cancelButton.Radius = 6;
            _cancelButton.DialogResult = DialogResult.Cancel;
            _cancelButton.AccessibleName = "Cancel browser account import";
            _cancelButton.TabIndex = 7;

            _importButton.Text = "Import ready accounts";
            _importButton.Size = new Size(Scale(184), Scale(36));
            _importButton.Margin = Padding.Empty;
            _importButton.Variant = ButtonVariant.Primary;
            _importButton.Glyph = Fluent.Glyphs.Download;
            _importButton.Font = OwnFont(Fluent.UiSemibold(9F));
            _importButton.Radius = 6;
            _importButton.AccessibleName = "Import ready browser accounts";
            _importButton.TabIndex = 8;

            buttons.Controls.Add(_cancelButton);
            buttons.Controls.Add(_importButton);
            content.Controls.Add(privacy, 0, 0);
            content.Controls.Add(buttons, 1, 0);
            footer.Controls.Add(content);
            return footer;
        }

        private void ConfigurePreviewGrid()
        {
            _previewGrid.Dock = DockStyle.Fill;
            _previewGrid.ReadOnly = true;
            _previewGrid.AllowUserToAddRows = false;
            _previewGrid.AllowUserToDeleteRows = false;
            _previewGrid.AllowUserToResizeRows = false;
            _previewGrid.MultiSelect = false;
            _previewGrid.RowHeadersVisible = false;
            _previewGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _previewGrid.EditMode = DataGridViewEditMode.EditProgrammatically;
            _previewGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _previewGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
            _previewGrid.RowTemplate.Height = Scale(32);
            _previewGrid.BorderStyle = BorderStyle.None;
            _previewGrid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            _previewGrid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            _previewGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _previewGrid.ColumnHeadersHeight = Scale(34);
            _previewGrid.BackgroundColor = Fluent.Surface;
            _previewGrid.GridColor = Fluent.Border;
            _previewGrid.EnableHeadersVisualStyles = false;
            _previewGrid.ShowCellErrors = false;
            _previewGrid.ShowCellToolTips = true;
            _previewGrid.StandardTab = true;
            _previewGrid.AccessibleName = "Browser account import preview rows";
            _previewGrid.TabIndex = 6;
            _previewGrid.ApplyColors(OwnFont(Fluent.Ui(9.25F)), OwnFont(Fluent.UiSemibold(9F)));
            _previewGrid.DefaultCellStyle.Padding = new Padding(Scale(9), 0, Scale(8), 0);
            _previewGrid.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            _previewGrid.ColumnHeadersDefaultCellStyle.Padding = new Padding(Scale(9), 0, Scale(8), 0);
            _previewGrid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;

            AddColumn("Row", "Row", 8F, 56, 56);
            AddColumn("Account", "Account", 24F, 140, 115);
            AddColumn("Website", "Website", 29F, 170, 135);
            AddColumn("Username", "Username", 22F, 140, 115);
            AddColumn("Status", "Import status", 17F, 140, 118);
        }

        private void AddColumn(string name, string header, float fillWeight, int width, int minimumWidth)
        {
            _previewGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = name,
                HeaderText = header,
                ReadOnly = true,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                AutoSizeMode = name == "Row" ? DataGridViewAutoSizeColumnMode.None : DataGridViewAutoSizeColumnMode.Fill,
                Width = Scale(width),
                FillWeight = fillWeight,
                MinimumWidth = Scale(minimumWidth)
            });
        }

        private void HookEvents()
        {
            _importButton.Click += ImportButton_Click;
        }

        private void RefreshPreview()
        {
            BrowserAccountPreviewResult next;
            try
            {
                next = BrowserAccountImporter.Preview(_document, _selectedMap, _key, _accounts);
            }
            catch (ObjectDisposedException)
            {
                _previewStatus.Text = "The vault session is no longer available. Close this dialog and unlock Lain again.";
                _previewStatus.ForeColor = Fluent.Danger;
                _importButton.Enabled = false;
                _issuesFilterButton.Enabled = false;
                _duplicatesFilterButton.Enabled = false;
                _invalidFilterButton.Enabled = false;
                _previewGrid.Rows.Clear();
                ShowEmptyState(Fluent.Glyphs.Warning, Fluent.Warning,
                    "Vault session unavailable", "Close this dialog and unlock Lain again before importing accounts.");
                return;
            }

            if (_preview != null) _preview.Dispose();
            _preview = next;

            _totalValue.Text = _preview.TotalRows.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
            _readyValue.Text = _preview.ReadyCount.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
            _duplicateValue.Text = _preview.DuplicateCount.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
            _invalidValue.Text = _preview.SkippedCount.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);

            bool validMapping = _preview.MappingError == null;
            _issuesFilterButton.Enabled = validMapping;
            _duplicatesFilterButton.Enabled = validMapping;
            _invalidFilterButton.Enabled = validMapping;
            _importButton.Enabled = validMapping && _preview.ReadyCount > 0;
            _importButton.Text = string.Format("Import {0:N0} accounts", _preview.ReadyCount);

            if (!validMapping)
            {
                _previewStatus.Text = "The CSV format could not be recognized.";
                _previewStatus.ForeColor = Fluent.Warning;
                _previewGrid.Rows.Clear();
                ShowEmptyState(Fluent.Glyphs.Warning, Fluent.Warning,
                    "Unsupported CSV format", "Export passwords using the browser's password CSV format, then try again.");
                return;
            }

            UpdateFilterButtons();
            RenderPreviewRows();
        }

        private void RenderPreviewRows()
        {
            if (_preview == null || _preview.MappingError != null)
            {
                _previewGrid.Rows.Clear();
                return;
            }

            List<BrowserAccountPreviewRow> visibleRows = new List<BrowserAccountPreviewRow>();
            int matchingCount;
            string rowType;

            switch (_activeFilter)
            {
                case PreviewFilter.Duplicates:
                    visibleRows.AddRange(_preview.DuplicateRows);
                    matchingCount = _preview.DuplicateCount;
                    rowType = "duplicate";
                    break;
                case PreviewFilter.Invalid:
                    visibleRows.AddRange(_preview.InvalidRows);
                    matchingCount = _preview.SkippedCount;
                    rowType = "invalid";
                    break;
                default:
                    visibleRows.AddRange(_preview.DuplicateRows);
                    visibleRows.AddRange(_preview.InvalidRows);
                    visibleRows.Sort((left, right) => left.RowNumber.CompareTo(right.RowNumber));
                    matchingCount = _preview.DuplicateCount + _preview.SkippedCount;
                    rowType = "issue";
                    break;
            }

            if (visibleRows.Count > BrowserAccountPreviewResult.MaximumPreviewRows)
                visibleRows.RemoveRange(BrowserAccountPreviewResult.MaximumPreviewRows,
                    visibleRows.Count - BrowserAccountPreviewResult.MaximumPreviewRows);

            if (matchingCount == 0)
            {
                switch (_activeFilter)
                {
                    case PreviewFilter.Duplicates:
                        _previewStatus.Text = "No exact duplicates found.";
                        break;
                    case PreviewFilter.Invalid:
                        _previewStatus.Text = "No invalid or incomplete rows found.";
                        break;
                    default:
                        _previewStatus.Text = _preview.TotalRows == 0
                            ? "No account rows were found."
                            : "No import issues found. All rows are ready to import.";
                        break;
                }
                _previewStatus.ForeColor = _activeFilter == PreviewFilter.Issues && _preview.TotalRows == 0
                    ? Fluent.TextSecondary
                    : Fluent.Success;
            }
            else
            {
                int shown = visibleRows.Count;
                _previewStatus.Text = matchingCount > shown
                    ? string.Format("Showing the first {0:N0} of {1:N0} {2} rows.", shown, matchingCount, rowType)
                    : string.Format("Showing {0:N0} {1} row{2}.", shown, rowType, shown == 1 ? string.Empty : "s");
                _previewStatus.ForeColor = Fluent.TextSecondary;
            }

            if (matchingCount == 0)
            {
                _previewGrid.Rows.Clear();
                if (_activeFilter == PreviewFilter.Issues && _preview.TotalRows == 0)
                {
                    ShowEmptyState(Fluent.Glyphs.Info, Fluent.TextSecondary,
                        "No account rows found", "This CSV contains no account records to import.");
                }
                else if (_activeFilter == PreviewFilter.Issues && _preview.ReadyCount == _preview.TotalRows)
                {
                    string count = _preview.ReadyCount.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
                    ShowEmptyState(Fluent.Glyphs.Checkmark, Fluent.Success,
                        string.Format("All {0} accounts are ready", count),
                        "No duplicates or invalid rows were found. You can safely import these accounts.");
                }
                else if (_activeFilter == PreviewFilter.Duplicates)
                {
                    ShowEmptyState(Fluent.Glyphs.Checkmark, Fluent.Success,
                        "No duplicates found", "No exact duplicate accounts were detected in this import.");
                }
                else if (_activeFilter == PreviewFilter.Invalid)
                {
                    ShowEmptyState(Fluent.Glyphs.Checkmark, Fluent.Success,
                        "No invalid rows found", "All rows meet the required fields for this import.");
                }
                else
                {
                    ShowEmptyState(Fluent.Glyphs.Checkmark, Fluent.Success,
                        "No import issues found", "All account rows are ready to import.");
                }
                return;
            }

            _emptyStatePanel.Visible = false;
            _previewGrid.Visible = true;

            List<DataGridViewRow> rows = new List<DataGridViewRow>(visibleRows.Count);
            foreach (BrowserAccountPreviewRow previewRow in visibleRows)
            {
                string status;
                Color statusColor;
                if (previewRow.State == BrowserAccountPreviewState.Duplicate)
                {
                    status = "Duplicate - skipped";
                    statusColor = Fluent.Caution;
                }
                else
                {
                    status = "Invalid - skipped";
                    statusColor = Fluent.Warning;
                }

                DataGridViewRow row = new DataGridViewRow();
                row.CreateCells(_previewGrid,
                    previewRow.RowNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    DisplayField(previewRow.Name),
                    DisplayField(previewRow.Url),
                    DisplayField(previewRow.Username),
                    status);
                row.Cells[4].Style.ForeColor = statusColor;
                rows.Add(row);
            }

            _previewGrid.SuspendLayout();
            try
            {
                _previewGrid.Rows.Clear();
                if (rows.Count > 0) _previewGrid.Rows.AddRange(rows.ToArray());
                _previewGrid.ClearSelection();
                _previewGrid.CurrentCell = null;
            }
            finally
            {
                _previewGrid.ResumeLayout();
            }
        }

        private static string DisplayField(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            const int maximumLength = 180;
            return value.Length <= maximumLength ? value : value.Substring(0, maximumLength - 1) + "\u2026";
        }

        private void ImportButton_Click(object sender, EventArgs e)
        {
            if (_preview == null || _preview.MappingError != null || _preview.ReadyCount == 0 || _selectedMap == null) return;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void ClearDisplayedRows()
        {
            _previewGrid.Rows.Clear();
        }

        private void ClearPreviewData()
        {
            ClearDisplayedRows();
            if (_preview != null)
            {
                _preview.Dispose();
                _preview = null;
            }
        }

        private Font OwnFont(Font font)
        {
            if (font != null) _ownedFonts.Add(font);
            return font;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ClearPreviewData();
                foreach (Font font in _ownedFonts) font.Dispose();
                _ownedFonts.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
