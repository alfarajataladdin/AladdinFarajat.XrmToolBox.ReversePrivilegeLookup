using McTools.Xrm.Connection;
using Microsoft.Xrm.Sdk;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using XrmToolBox.Extensibility;
using XrmToolBox.Extensibility.Interfaces;
using Label = System.Windows.Forms.Label;
namespace AladdinFarajat.XrmToolBox.ReversePrivilegeLookup
{
    public partial class MyPluginControl : PluginControlBase, IGitHubPlugin
    {
        private readonly PrivilegeLookupService _lookupService = new PrivilegeLookupService();
        private List<PrivilegeItem> _allPrivileges = new List<PrivilegeItem>();
        private List<RoleMatch> _currentRoles = new List<RoleMatch>();
        private List<EffectiveUserMatch> _currentUsers = new List<EffectiveUserMatch>();

        // UI Controls
        private ToolStrip _toolStrip;
        private ToolStripButton _btnLoad;
        private ToolStripComboBox _cmbScope;
        private ToolStripComboBox _cmbTable;
        private ToolStripTextBox _txtSearch;
        private ToolStripButton _btnExportCsv;
        private ComboBox _cmbPrivilege;
        private DataGridView _gridRoles;
        private DataGridView _gridUsers;
        private Label _lblRolesHeader;
        private Label _lblUsersHeader;

        public string RepositoryName => "XrmToolBox.ReversePrivilegeLookup";
        public string UserName => "aladdinfarajat";

        public MyPluginControl()
        {
            InitializeComponent();
            BuildResponsiveLayout();
        }

        private void BuildResponsiveLayout()
        {
            this.Controls.Clear();

            // 1. Top Toolbar
            _toolStrip = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4) };

            _btnLoad = new ToolStripButton("Load Privileges") { DisplayStyle = ToolStripItemDisplayStyle.Text, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            _btnLoad.Click += (s, e) => ExecuteMethod(LoadPrivilegesAsync);

            _cmbScope = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145 };
            _cmbScope.Items.AddRange(new object[] { "All Privileges", "Table Privileges", "Misc Privileges" });
            _cmbScope.SelectedIndex = 0;
            _cmbScope.SelectedIndexChanged += (s, e) => PopulateTableDropdown();

            _cmbTable = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
            _cmbTable.SelectedIndexChanged += (s, e) => FilterPrivilegeDropdown();

            _txtSearch = new ToolStripTextBox { Width = 180, ToolTipText = "Filter by privilege name (e.g. ExportToExcel, Delete)" };
            _txtSearch.TextChanged += (s, e) => FilterPrivilegeDropdown();

            _btnExportCsv = new ToolStripButton("Export CSV") { DisplayStyle = ToolStripItemDisplayStyle.Text };
            _btnExportCsv.Click += (s, e) => ExportToCsv();

            _toolStrip.Items.Add(_btnLoad);
            _toolStrip.Items.Add(new ToolStripSeparator());
            _toolStrip.Items.Add(new ToolStripLabel("Scope:"));
            _toolStrip.Items.Add(_cmbScope);
            _toolStrip.Items.Add(new ToolStripLabel("Table:"));
            _toolStrip.Items.Add(_cmbTable);
            _toolStrip.Items.Add(new ToolStripLabel("Search:"));
            _toolStrip.Items.Add(_txtSearch);
            _toolStrip.Items.Add(new ToolStripSeparator());
            _toolStrip.Items.Add(_btnExportCsv);

            // 2. Privilege Picker Bar
            var topPickerPanel = new Panel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(8, 8, 8, 4) };
            var lblPriv = new Label { Text = "Select Privilege:", Dock = DockStyle.Left, Width = 115, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            _cmbPrivilege = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9.5F) };
            _cmbPrivilege.SelectedIndexChanged += (s, e) => ExecuteMethod(LookupSelectedPrivilegeAsync);
            topPickerPanel.Controls.Add(_cmbPrivilege);
            topPickerPanel.Controls.Add(lblPriv);

            // 3. Split Container for Roles (Left) and Effective Users (Right)
            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 420, Padding = new Padding(8) };
            split.SizeChanged += (s, e) =>
            {
                if (split.Width > 300)
                    split.SplitterDistance = (int)(split.Width * 0.42);
            };
            _lblRolesHeader = new Label { Text = "Matching Security Roles (0)", Dock = DockStyle.Top, Height = 26, Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
            _gridRoles = CreateStyledGrid();
            _gridRoles.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "RoleName", HeaderText = "Security Role", FillWeight = 55 });
            _gridRoles.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "AccessDepth", HeaderText = "Access Depth", FillWeight = 45 });
            _gridRoles.CellFormatting += GridRoles_CellFormatting;
            _gridRoles.SelectionChanged += (s, e) => ExecuteMethod(LoadUsersForSelectedRoleAsync);
            split.Panel1.Controls.Add(_gridRoles);
            split.Panel1.Controls.Add(_lblRolesHeader);

            _lblUsersHeader = new Label { Text = "Effective Enabled Users (Select a role)", Dock = DockStyle.Top, Height = 26, Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
            _gridUsers = CreateStyledGrid();
            _gridUsers.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "FullName", HeaderText = "Full Name", FillWeight = 30 });
            _gridUsers.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "DomainName", HeaderText = "User Name / Email", FillWeight = 30 });
            _gridUsers.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "BusinessUnit", HeaderText = "Business Unit", FillWeight = 20 });
            _gridUsers.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "AssignmentSource", HeaderText = "Source", FillWeight = 20 });
            split.Panel2.Controls.Add(_gridUsers);
            split.Panel2.Controls.Add(_lblUsersHeader);

            this.Controls.Add(split);
            this.Controls.Add(topPickerPanel);
            this.Controls.Add(_toolStrip);
        }

        private DataGridView CreateStyledGrid()
        {
            return new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                ReadOnly = true,
                AllowUserToAddRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
        }

        private void LoadPrivilegesAsync()
        {
            WorkAsync(new WorkAsyncInfo
            {
                Message = "Loading Dataverse privileges and table mappings...",
                Work = (worker, args) =>
                {
                    args.Result = _lookupService.LoadAllPrivileges(Service);
                },
                PostWorkCallBack = (args) =>
                {
                    if (args.Error != null)
                    {
                        MessageBox.Show(args.Error.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    _allPrivileges = (List<PrivilegeItem>)args.Result;
                    PopulateTableDropdown();
                }
            });
        }

        private void PopulateTableDropdown()
        {
            string scope = _cmbScope.SelectedItem?.ToString() ?? "All Privileges";
            _cmbTable.Items.Clear();
            _cmbTable.Items.Add("(All Tables)");

            if (scope != "Misc Privileges")
            {
                var tables = _allPrivileges
                    .Where(p => p.EntityLogicalName != "none")
                    .Select(p => p.EntityLogicalName)
                    .Distinct()
                    .OrderBy(t => t)
                    .ToArray();
                _cmbTable.Items.AddRange(tables);
            }

            int accountIdx = _cmbTable.Items.IndexOf("account");
            _cmbTable.SelectedIndex = accountIdx >= 0 ? accountIdx : 0;
            FilterPrivilegeDropdown();
        }

        private void FilterPrivilegeDropdown()
        {
            string scope = _cmbScope.SelectedItem?.ToString() ?? "All Privileges";
            string selectedTable = _cmbTable.SelectedItem?.ToString() ?? "(All Tables)";
            string search = (_txtSearch.Text ?? "").Trim();

            IEnumerable<PrivilegeItem> filtered = _allPrivileges;

            if (scope == "Table Privileges")
                filtered = filtered.Where(p => p.EntityLogicalName != "none");
            else if (scope == "Misc Privileges")
                filtered = filtered.Where(p => p.EntityLogicalName == "none");

            if (selectedTable != "(All Tables)")
                filtered = filtered.Where(p => p.EntityLogicalName == selectedTable);

            if (!string.IsNullOrEmpty(search))
                filtered = filtered.Where(p => p.DisplayLabel.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);

            var list = filtered.ToList();
            _cmbPrivilege.DataSource = null;
            _cmbPrivilege.DisplayMember = "DisplayLabel";
            _cmbPrivilege.ValueMember = "PrivilegeId";
            _cmbPrivilege.DataSource = list;
        }

        private void LookupSelectedPrivilegeAsync()
        {
            if (!(_cmbPrivilege.SelectedItem is PrivilegeItem selected)) return;

            WorkAsync(new WorkAsyncInfo
            {
                Message = $"Finding roles with {selected.Name}...",
                Work = (worker, args) =>
                {
                    args.Result = _lookupService.FindRolesForPrivilege(Service, selected.PrivilegeId);
                },
                PostWorkCallBack = (args) =>
                {
                    if (args.Error != null)
                    {
                        MessageBox.Show(args.Error.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    _currentRoles = (List<RoleMatch>)args.Result;
                    _gridRoles.DataSource = _currentRoles;
                    _lblRolesHeader.Text = $"Matching Security Roles ({_currentRoles.Count})";

                    if (_currentRoles.Count == 0)
                    {
                        _currentUsers.Clear();
                        _gridUsers.DataSource = null;
                        _lblUsersHeader.Text = "Effective Enabled Users (0)";
                    }
                }
            });
        }

        private void LoadUsersForSelectedRoleAsync()
        {
            if (_gridRoles.CurrentRow?.DataBoundItem is RoleMatch role)
            {
                WorkAsync(new WorkAsyncInfo
                {
                    Message = $"Resolving users for {role.RoleName}...",
                    Work = (worker, args) =>
                    {
                        args.Result = _lookupService.FindUsersForRootRole(Service, role.RootRoleId);
                    },
                    PostWorkCallBack = (args) =>
                    {
                        if (args.Error != null) return;
                        _currentUsers = (List<EffectiveUserMatch>)args.Result;
                        _gridUsers.DataSource = _currentUsers;
                        _lblUsersHeader.Text = $"Effective Enabled Users in '{role.RoleName}' ({_currentUsers.Count})";
                    }
                });
            }
        }

        private void GridRoles_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (_gridRoles.Columns[e.ColumnIndex].DataPropertyName == "AccessDepth" && e.Value != null)
            {
                string val = e.Value.ToString();
                if (val.StartsWith("Organization"))
                {
                    e.CellStyle.BackColor = Color.FromArgb(254, 226, 226);
                    e.CellStyle.ForeColor = Color.DarkRed;
                }
                else if (val.StartsWith("Parent") || val.StartsWith("Business Unit"))
                {
                    e.CellStyle.BackColor = Color.FromArgb(254, 243, 199);
                    e.CellStyle.ForeColor = Color.FromArgb(146, 64, 14);
                }
                else
                {
                    e.CellStyle.BackColor = Color.FromArgb(220, 252, 231);
                    e.CellStyle.ForeColor = Color.DarkGreen;
                }
            }
        }

        private void ExportToCsv()
        {
            if (_currentRoles.Count == 0)
            {
                MessageBox.Show("Run a privilege lookup first before exporting.", "Nothing to Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var sfd = new SaveFileDialog { Filter = "CSV File (*.csv)|*.csv", FileName = "ReversePrivilegeAudit.csv" })
            {
                if (sfd.ShowDialog() != DialogResult.OK) return;

                var sb = new StringBuilder();
                sb.AppendLine("Privilege,RoleName,AccessDepth,UserFullName,UserDomainName,BusinessUnit,AssignmentSource");
                string privName = (_cmbPrivilege.SelectedItem as PrivilegeItem)?.Name ?? "";
                string selectedRole = (_gridRoles.CurrentRow?.DataBoundItem as RoleMatch)?.RoleName ?? "";

                foreach (var r in _currentRoles)
                {
                    if (r.RoleName == selectedRole && _currentUsers.Count > 0)
                    {
                        foreach (var u in _currentUsers)
                            sb.AppendLine($"\"{privName}\",\"{r.RoleName}\",\"{r.AccessDepth}\",\"{u.FullName}\",\"{u.DomainName}\",\"{u.BusinessUnit}\",\"{u.AssignmentSource}\"");
                    }
                    else
                    {
                        sb.AppendLine($"\"{privName}\",\"{r.RoleName}\",\"{r.AccessDepth}\",\"\",\"\",\"\",\"\"");
                    }
                }

                File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
                MessageBox.Show("Audit report exported successfully.", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        public override void UpdateConnection(IOrganizationService newService, ConnectionDetail detail, string actionName, object parameter)
        {
            base.UpdateConnection(newService, detail, actionName, parameter);
            _allPrivileges.Clear();
            _currentRoles.Clear();
            _currentUsers.Clear();
            _gridRoles.DataSource = null;
            _gridUsers.DataSource = null;
        }
    }
}