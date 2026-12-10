using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;

namespace COOL_SW_Addin
{
    public class CoolTaskPaneControl : UserControl
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wp, string lp);
        private const int EM_SETCUEBANNER = 0x1501;

        private readonly ISldWorks _swApp;
        private ScanResult _currentScan;
        private List<PartItem> _viewItems = new List<PartItem>();
        private ProjectBomResult _currentBom;
        private List<BomItem> _bomViewItems = new List<BomItem>();
        private bool _isBusy;
        private bool _cancelRequested;

        // Shared Top/Bottom Chrome
        private TabControl _tabs;
        private ProgressBar _progressBar;
        private Label _lblStatus;

        // ==================== Tab 1: 加工件出图 Controls ====================
        private Button _btnScanAsm;
        private Button _btnScanFolder;
        private CheckBox _chkOnlyVisible;
        private ComboBox _cmbFilter;
        private Button _btnSelectFab;
        private Button _btnSelectAll;
        private Button _btnSelectNone;
        private Label _lblStats;
        private DataGridView _grid;

        private ComboBox _cmbMaterial;
        private ComboBox _cmbFinish;
        private Button _btnApplyMat;
        private TextBox _txtTemplate;
        private Button _btnBrowseTpl;

        private CheckBox _chkDxf;
        private CheckBox _chkBendLines;
        private CheckBox _chkStep;
        private CheckBox _chkAutoDim;
        private CheckBox _chkSldDrw;
        private CheckBox _chkPdf;
        private CheckBox _chkDwg;
        private CheckBox _chkTechNote;
        private CheckBox _chkHiddenLines;
        private CheckBox _chkIsoHiddenLines;

        private Button _btnExport;
        private Button _btnCopyParts;
        private Button _btnStop;

        // ==================== Tab 2: 全项目BOM检索 Controls ====================
        private Button _btnScanBom;
        private CheckBox _chkBomOnlyVisible;
        private ComboBox _cmbBomCat;
        private Button _btnBomFastenersQuick;
        private TextBox _txtBomSearch;
        private Button _btnBomClearSearch;
        private Label _lblBomSummary;
        private DataGridView _gridBom;
        private Button _btnExportFullExcel;
        private Button _btnExportFastenerExcel;

        private static readonly string[] CommonMaterials = new string[]
        {
            "6061-T6 铝合金",
            "7075-T6 铝合金",
            "5052-H32 铝板",
            "45钢",
            "Q235B 碳钢",
            "SPCC 冷轧板",
            "SECC 镀锌板",
            "304 不锈钢",
            "316 不锈钢",
            "Cr12MoV 模具钢",
            "POM 赛钢(黑)",
            "POM 赛钢(白)",
            "尼龙 PA6",
            "亚克力 PMMA(透明)",
            "电木板(黑)"
        };

        private static readonly string[] CommonFinishes = new string[]
        {
            "机加工本色，去毛刺，Ra1.6",
            "本色阳极氧化(亮银)",
            "喷砂(120目)+本色阳极氧化",
            "喷砂(120目)+黑色阳极氧化",
            "硬质阳极氧化(黑)",
            "发黑(氧化发蓝)",
            "镀锌(蓝白锌)",
            "镀硬铬",
            "化学镀镍",
            "静电喷塑(RAL7035浅灰)",
            "静电喷塑(亚光黑)",
            "拉丝本色",
            "钝化处理",
            "本色去毛刺(免处理)"
        };

        public CoolTaskPaneControl(ISldWorks swApp)
        {
            _swApp = swApp;
            InitializeUI();
            InitDefaultTemplate();
        }

        private void InitializeUI()
        {
            this.SuspendLayout();
            this.BackColor = Color.FromArgb(245, 247, 250);
            this.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            this.MinimumSize = new Size(300, 500);
            this.Size = new Size(410, 780);

            // 1. Top Header Banner
            var pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 52,
                BackColor = Color.FromArgb(24, 54, 97),
                Padding = new Padding(10, 6, 10, 6)
            };
            var lblBrand = new Label
            {
                Text = "COOL  工程出图 & 项目BOM助手",
                UseMnemonic = false,
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 10.8f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(10, 6)
            };
            var lblSub = new Label
            {
                Text = "加工件智能出图 · 全项目螺栓/物料检索 · 分类Excel导出  v2.0",
                ForeColor = Color.FromArgb(191, 219, 254),
                Font = new Font("Microsoft YaHei UI", 7.6f, FontStyle.Regular),
                AutoSize = true,
                Location = new Point(11, 30)
            };
            pnlHeader.Controls.Add(lblBrand);
            pnlHeader.Controls.Add(lblSub);

            // 2. Shared Bottom Progress & Status Bar
            var pnlFooter = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 38,
                Padding = new Padding(6, 2, 6, 4),
                BackColor = Color.FromArgb(226, 232, 240)
            };
            _progressBar = new ProgressBar
            {
                Dock = DockStyle.Top,
                Height = 12,
                Style = ProgressBarStyle.Continuous
            };
            _lblStatus = new Label
            {
                Dock = DockStyle.Fill,
                Text = "就绪：可切换【加工件出图】或【全项目BOM检索】",
                ForeColor = Color.FromArgb(30, 41, 59),
                Font = new Font("Microsoft YaHei UI", 7.8f),
                TextAlign = ContentAlignment.MiddleLeft
            };
            pnlFooter.Controls.Add(_lblStatus);
            pnlFooter.Controls.Add(_progressBar);

            // 3. Center Dual-Tab Workspace
            _tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold),
                Padding = new Point(10, 4)
            };

            var tabFab = new TabPage("加工件出图")
            {
                BackColor = Color.FromArgb(245, 247, 250),
                Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Regular)
            };
            BuildFabTab(tabFab);

            var tabBom = new TabPage("全项目BOM检索(Excel)")
            {
                BackColor = Color.FromArgb(245, 247, 250),
                Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Regular)
            };
            BuildBomTab(tabBom);

            _tabs.TabPages.Add(tabFab);
            _tabs.TabPages.Add(tabBom);

            // Reverse Z-order for WinForms docking
            this.Controls.Add(_tabs);
            this.Controls.Add(pnlFooter);
            this.Controls.Add(pnlHeader);

            this.ResumeLayout(true);
        }

        private void BuildFabTab(TabPage page)
        {
            // Top Scan Buttons
            var pnlTopActions = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 38,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(6, 5, 6, 2)
            };
            pnlTopActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            pnlTopActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            _btnScanAsm = new Button
            {
                Text = "一键扫描当前总装",
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 3, 0)
            };
            _btnScanAsm.FlatAppearance.BorderSize = 0;
            _btnScanAsm.Click += (s, e) => TriggerScanActiveAssembly();

            _btnScanFolder = new Button
            {
                Text = "扫描文件夹(PRT/STEP)",
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(30, 58, 95),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(3, 0, 0, 0)
            };
            _btnScanFolder.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
            _btnScanFolder.Click += (s, e) => TriggerScanFolder();

            pnlTopActions.Controls.Add(_btnScanAsm, 0, 0);
            pnlTopActions.Controls.Add(_btnScanFolder, 1, 0);

            // Filter & Quick Select Toolbar
            var pnlFilter = new Panel
            {
                Dock = DockStyle.Top,
                Height = 72,
                Padding = new Padding(6, 2, 6, 2)
            };

            _chkOnlyVisible = new CheckBox
            {
                Text = "只扫描可见件（自动跳过已隐藏零件及子装配）",
                Checked = true,
                AutoSize = true,
                Location = new Point(7, 2),
                ForeColor = Color.FromArgb(29, 78, 216),
                Font = new Font("Microsoft YaHei UI", 8.1f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };

            _cmbFilter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(6, 24),
                Width = 136,
                Font = new Font("Microsoft YaHei UI", 8.0f)
            };
            _cmbFilter.Items.AddRange(new object[]
            {
                "显示全部分类",
                "只看加工件(钣金+机加)",
                "只看钣金加工件",
                "只看机加加工件",
                "只看待确认(导入/型材)",
                "只看标准外购件"
            });
            _cmbFilter.SelectedIndex = 0;
            _cmbFilter.SelectedIndexChanged += (s, e) => RefreshGridView();

            _btnSelectFab = CreateMiniButton("只勾加工件", 148, 23, 70);
            _btnSelectFab.Click += (s, e) => SelectOnlyFabrication();

            _btnSelectAll = CreateMiniButton("全选", 222, 23, 44);
            _btnSelectAll.Click += (s, e) => SetCurrentVisibleSelection(true);

            _btnSelectNone = CreateMiniButton("清空", 270, 23, 44);
            _btnSelectNone.Click += (s, e) => SetCurrentVisibleSelection(false);

            _lblStats = new Label
            {
                Text = "提示：点行高亮3D零件；材质/表面/数量可直接双击修改",
                ForeColor = Color.FromArgb(71, 85, 105),
                Font = new Font("Microsoft YaHei UI", 7.6f),
                AutoSize = true,
                Location = new Point(6, 51)
            };

            pnlFilter.Controls.Add(_chkOnlyVisible);
            pnlFilter.Controls.Add(_cmbFilter);
            pnlFilter.Controls.Add(_btnSelectFab);
            pnlFilter.Controls.Add(_btnSelectAll);
            pnlFilter.Controls.Add(_btnSelectNone);
            pnlFilter.Controls.Add(_lblStats);

            // Bottom Settings + Export Panel
            var pnlBottomContainer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 238,
                Padding = new Padding(6, 3, 6, 4),
                BackColor = Color.FromArgb(241, 245, 249)
            };

            var grpCfg = new GroupBox
            {
                Text = "导出设置（材质 / 表面 / 模板 / 输出项）",
                Dock = DockStyle.Top,
                Height = 190,
                Font = new Font("Microsoft YaHei UI", 8.1f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 58, 95),
                Padding = new Padding(6, 3, 6, 3)
            };

            var tblCfg = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 7,
                Font = new Font("Microsoft YaHei UI", 7.9f, FontStyle.Regular),
                ForeColor = Color.FromArgb(30, 41, 59)
            };
            tblCfg.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
            tblCfg.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            tblCfg.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50));
            tblCfg.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            tblCfg.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            for (int r = 1; r < 7; r++) tblCfg.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));

            // Row 0: Material + Finish
            tblCfg.Controls.Add(new Label { Text = "材质:", TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill }, 0, 0);
            _cmbMaterial = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDown,
                DropDownWidth = 175,
                MaxDropDownItems = 12,
                Margin = new Padding(0, 1, 5, 1)
            };
            _cmbMaterial.Items.AddRange(CommonMaterials);
            tblCfg.Controls.Add(_cmbMaterial, 1, 0);

            tblCfg.Controls.Add(new Label { Text = "表面:", TextAlign = ContentAlignment.MiddleRight, Dock = DockStyle.Fill }, 2, 0);
            _cmbFinish = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDown,
                DropDownWidth = 205,
                MaxDropDownItems = 12,
                Margin = new Padding(2, 1, 0, 1)
            };
            _cmbFinish.Items.AddRange(CommonFinishes);
            tblCfg.Controls.Add(_cmbFinish, 3, 0);

            // Row 1: Template + Apply Craft
            tblCfg.Controls.Add(new Label { Text = "图框:", TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill }, 0, 1);
            _txtTemplate = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, ReadOnly = true, BackColor = Color.White, Margin = new Padding(0, 1, 5, 1) };
            tblCfg.Controls.Add(_txtTemplate, 1, 1);

            _btnBrowseTpl = new Button { Text = "选模板", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = Color.White, Margin = new Padding(0, 1, 3, 1) };
            _btnBrowseTpl.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
            _btnBrowseTpl.Click += (s, e) => BrowseTemplate();
            tblCfg.Controls.Add(_btnBrowseTpl, 2, 1);

            _btnApplyMat = new Button { Text = "工艺填入已勾项", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = Color.White, Margin = new Padding(2, 1, 0, 1) };
            _btnApplyMat.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
            _btnApplyMat.Click += (s, e) => ApplyMaterialToSelected();
            tblCfg.Controls.Add(_btnApplyMat, 3, 1);

            // Rows 2-6: Export Options
            _chkDxf = CreateCheck("钣金1:1展开DXF", true);
            _chkBendLines = CreateCheck("DXF含折弯线", true);
            _chkStep = CreateCheck("机加3D STEP", true);
            _chkAutoDim = CreateCheck("自动标尺寸+异型孔", true);
            _chkSldDrw = CreateCheck("保存 SLDDRW", true);
            _chkPdf = CreateCheck("导出 PDF(全页)", true);
            _chkDwg = CreateCheck("导出 DWG", true);
            _chkTechNote = CreateCheck("加国标技术要求", true);
            _chkHiddenLines = CreateCheck("视图透视(显示隐藏线)", true);
            _chkIsoHiddenLines = CreateCheck("轴测图也透视", false);

            tblCfg.Controls.Add(_chkDxf, 0, 2); tblCfg.SetColumnSpan(_chkDxf, 2);
            tblCfg.Controls.Add(_chkBendLines, 2, 2); tblCfg.SetColumnSpan(_chkBendLines, 2);
            tblCfg.Controls.Add(_chkStep, 0, 3); tblCfg.SetColumnSpan(_chkStep, 2);
            tblCfg.Controls.Add(_chkAutoDim, 2, 3); tblCfg.SetColumnSpan(_chkAutoDim, 2);
            tblCfg.Controls.Add(_chkSldDrw, 0, 4); tblCfg.SetColumnSpan(_chkSldDrw, 2);
            tblCfg.Controls.Add(_chkPdf, 2, 4); tblCfg.SetColumnSpan(_chkPdf, 2);
            tblCfg.Controls.Add(_chkDwg, 0, 5); tblCfg.SetColumnSpan(_chkDwg, 2);
            tblCfg.Controls.Add(_chkTechNote, 2, 5); tblCfg.SetColumnSpan(_chkTechNote, 2);
            tblCfg.Controls.Add(_chkHiddenLines, 0, 6); tblCfg.SetColumnSpan(_chkHiddenLines, 2);
            tblCfg.Controls.Add(_chkIsoHiddenLines, 2, 6); tblCfg.SetColumnSpan(_chkIsoHiddenLines, 2);

            grpCfg.Controls.Add(tblCfg);

            // Action Run Bar
            var pnlRun = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 38,
                ColumnCount = 3,
                RowCount = 1,
                Padding = new Padding(0, 5, 0, 2)
            };
            pnlRun.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52f));
            pnlRun.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28f));
            pnlRun.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));

            _btnExport = new Button
            {
                Text = "一键批量出图",
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(22, 163, 74),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 3, 0)
            };
            _btnExport.FlatAppearance.BorderSize = 0;
            _btnExport.Click += (s, e) => RunExportSelected();

            _btnCopyParts = new Button
            {
                Text = "提取副本",
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(30, 58, 95),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(2, 0, 2, 0)
            };
            _btnCopyParts.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
            _btnCopyParts.Click += (s, e) => RunCopySelected();

            _btnStop = new Button
            {
                Text = "停止",
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(239, 68, 68),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold),
                Enabled = false,
                Margin = new Padding(2, 0, 0, 0)
            };
            _btnStop.FlatAppearance.BorderSize = 0;
            _btnStop.Click += (s, e) => { _cancelRequested = true; SetStatus("正在停止，等待当前零件完成..."); };

            pnlRun.Controls.Add(_btnExport, 0, 0);
            pnlRun.Controls.Add(_btnCopyParts, 1, 0);
            pnlRun.Controls.Add(_btnStop, 2, 0);

            pnlBottomContainer.Controls.Add(pnlRun);
            pnlBottomContainer.Controls.Add(grpCfg);

            // Center DataGridView
            _grid = CreateStyledGrid();
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "colSel", HeaderText = "选", Width = 28, ReadOnly = false });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colName", HeaderText = "零件名称", Width = 108, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colCat", HeaderText = "分类", Width = 76, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colQty", HeaderText = "数", Width = 32, ReadOnly = false });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colThick", HeaderText = "板厚", Width = 42, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colBox", HeaderText = "外形(mm)", Width = 88, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colMat", HeaderText = "材质", Width = 84, ReadOnly = false });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colFinish", HeaderText = "表面处理", Width = 104, ReadOnly = false });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colFeat", HeaderText = "特征/异型孔", Width = 115, ReadOnly = true });

            _grid.CurrentCellDirtyStateChanged += Grid_CurrentCellDirtyStateChanged;
            _grid.CellValueChanged += Grid_CellValueChanged;
            _grid.CellClick += Grid_CellClick;

            var pnlGridWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 2, 6, 2) };
            pnlGridWrap.Controls.Add(_grid);

            page.Controls.Add(pnlGridWrap);
            page.Controls.Add(pnlBottomContainer);
            page.Controls.Add(pnlFilter);
            page.Controls.Add(pnlTopActions);
        }

        private void BuildBomTab(TabPage page)
        {
            // 1. Top Scan Button + Visibility Toggle
            var pnlBomTop = new Panel
            {
                Dock = DockStyle.Top,
                Height = 62,
                Padding = new Padding(6, 6, 6, 2)
            };

            _btnScanBom = new Button
            {
                Text = "一键检索项目全部物料（螺栓 / 加工件 / 标准件 / 电气）",
                Dock = DockStyle.Top,
                Height = 32,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnScanBom.FlatAppearance.BorderSize = 0;
            _btnScanBom.Click += (s, e) => TriggerScanProjectBom();

            _chkBomOnlyVisible = new CheckBox
            {
                Text = "只检索可见组件（不勾选则检索包含隐藏件在内的整个项目）",
                Checked = true,
                Dock = DockStyle.Bottom,
                Height = 22,
                ForeColor = Color.FromArgb(29, 78, 216),
                Font = new Font("Microsoft YaHei UI", 7.9f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };

            pnlBomTop.Controls.Add(_chkBomOnlyVisible);
            pnlBomTop.Controls.Add(_btnScanBom);

            // 2. Filter, Search & KPI Summary Bar
            var pnlBomFilter = new Panel
            {
                Dock = DockStyle.Top,
                Height = 96,
                Padding = new Padding(6, 2, 6, 2)
            };

            var tblSearch = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 54,
                ColumnCount = 2,
                RowCount = 2
            };
            tblSearch.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66f));
            tblSearch.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34f));
            tblSearch.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            tblSearch.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));

            _cmbBomCat = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Microsoft YaHei UI", 8.0f),
                Margin = new Padding(0, 1, 4, 2)
            };
            _cmbBomCat.Items.Add("显示全部分类");
            foreach (string cat in ProjectBomEngine.CategoryOrder) _cmbBomCat.Items.Add(cat);
            _cmbBomCat.SelectedIndex = 0;
            _cmbBomCat.SelectedIndexChanged += (s, e) => RefreshBomGrid();

            _btnBomFastenersQuick = new Button
            {
                Text = "只看螺栓/紧固件",
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(239, 246, 255),
                ForeColor = Color.FromArgb(29, 78, 216),
                Font = new Font("Microsoft YaHei UI", 7.9f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(2, 1, 0, 2)
            };
            _btnBomFastenersQuick.FlatAppearance.BorderColor = Color.FromArgb(147, 197, 253);
            _btnBomFastenersQuick.Click += (s, e) =>
            {
                _cmbBomCat.SelectedIndex = 1; // 紧固件
                _txtBomSearch.Text = "";
                RefreshBomGrid();
            };

            _txtBomSearch = new TextBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei UI", 8.1f),
                Margin = new Padding(0, 2, 4, 1)
            };
            _txtBomSearch.HandleCreated += (s, e) =>
            {
                try { SendMessage(_txtBomSearch.Handle, EM_SETCUEBANNER, (IntPtr)1, "输入关键词搜索（如 M5 / 20 / 气缸 / PLC）"); } catch { }
            };
            _txtBomSearch.TextChanged += (s, e) => RefreshBomGrid();

            _btnBomClearSearch = new Button
            {
                Text = "清空筛选",
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(51, 65, 85),
                Font = new Font("Microsoft YaHei UI", 7.9f),
                Cursor = Cursors.Hand,
                Margin = new Padding(2, 2, 0, 1)
            };
            _btnBomClearSearch.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
            _btnBomClearSearch.Click += (s, e) =>
            {
                _cmbBomCat.SelectedIndex = 0;
                _txtBomSearch.Text = "";
                RefreshBomGrid();
            };

            tblSearch.Controls.Add(_cmbBomCat, 0, 0);
            tblSearch.Controls.Add(_btnBomFastenersQuick, 1, 0);
            tblSearch.Controls.Add(_txtBomSearch, 0, 1);
            tblSearch.Controls.Add(_btnBomClearSearch, 1, 1);

            _lblBomSummary = new Label
            {
                Dock = DockStyle.Fill,
                Text = "输入关键字可即时搜索（如 M5 / 20 / 螺钉 / 气缸 / PLC）；点表格行可在3D窗口高亮",
                ForeColor = Color.FromArgb(51, 65, 85),
                Font = new Font("Microsoft YaHei UI", 7.6f),
                TextAlign = ContentAlignment.MiddleLeft
            };

            pnlBomFilter.Controls.Add(_lblBomSummary);
            pnlBomFilter.Controls.Add(tblSearch);

            // 3. Bottom Export Excel Buttons
            var pnlBomExport = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 82,
                Padding = new Padding(6, 5, 6, 6),
                BackColor = Color.FromArgb(241, 245, 249)
            };

            _btnExportFullExcel = new Button
            {
                Text = "一键导出全项目分类 Excel (.xlsx)  [8类自动分表]",
                Dock = DockStyle.Top,
                Height = 36,
                BackColor = Color.FromArgb(22, 163, 74),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnExportFullExcel.FlatAppearance.BorderSize = 0;
            _btnExportFullExcel.Click += (s, e) => RunExportFullBomExcel();

            _btnExportFastenerExcel = new Button
            {
                Text = "仅导出紧固件采购表 Excel (.xlsx)  [含M规格统计与+10%余量]",
                Dock = DockStyle.Bottom,
                Height = 30,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(24, 54, 97),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnExportFastenerExcel.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
            _btnExportFastenerExcel.Click += (s, e) => RunExportFastenerExcel();

            pnlBomExport.Controls.Add(_btnExportFastenerExcel);
            pnlBomExport.Controls.Add(_btnExportFullExcel);

            // 4. Center BOM Grid
            _gridBom = CreateStyledGrid();
            _gridBom.Columns.Add(new DataGridViewTextBoxColumn { Name = "bSubType", HeaderText = "类型", Width = 96, ReadOnly = true });
            _gridBom.Columns.Add(new DataGridViewTextBoxColumn { Name = "bThread", HeaderText = "规格(M)", Width = 54, ReadOnly = true });
            _gridBom.Columns.Add(new DataGridViewTextBoxColumn { Name = "bLen", HeaderText = "长度", Width = 44, ReadOnly = true });
            _gridBom.Columns.Add(new DataGridViewTextBoxColumn { Name = "bQty", HeaderText = "数量", Width = 42, ReadOnly = true });
            _gridBom.Columns.Add(new DataGridViewTextBoxColumn { Name = "bName", HeaderText = "零件/元件名称", Width = 118, ReadOnly = true });
            _gridBom.Columns.Add(new DataGridViewTextBoxColumn { Name = "bStd", HeaderText = "标准/型号", Width = 86, ReadOnly = true });
            _gridBom.Columns.Add(new DataGridViewTextBoxColumn { Name = "bCat", HeaderText = "物料大类", Width = 110, ReadOnly = true });
            _gridBom.Columns.Add(new DataGridViewTextBoxColumn { Name = "bUsage", HeaderText = "所属子装配", Width = 135, ReadOnly = true });
            _gridBom.Columns.Add(new DataGridViewTextBoxColumn { Name = "bBox", HeaderText = "外形(mm)", Width = 90, ReadOnly = true });
            _gridBom.Columns.Add(new DataGridViewTextBoxColumn { Name = "bNote", HeaderText = "备注", Width = 96, ReadOnly = false });

            _gridBom.CellClick += GridBom_CellClick;
            _gridBom.CellValueChanged += GridBom_CellValueChanged;

            var pnlBomGridWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 2, 6, 2) };
            pnlBomGridWrap.Controls.Add(_gridBom);

            page.Controls.Add(pnlBomGridWrap);
            page.Controls.Add(pnlBomExport);
            page.Controls.Add(pnlBomFilter);
            page.Controls.Add(pnlBomTop);
        }

        private DataGridView CreateStyledGrid()
        {
            var g = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                GridColor = Color.FromArgb(226, 232, 240),
                AutoGenerateColumns = false,
                ColumnHeadersHeight = 25,
                RowTemplate = { Height = 23 },
                Font = new Font("Microsoft YaHei UI", 8.0f)
            };
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(241, 245, 249);
            g.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(30, 41, 59);
            g.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Bold);
            return g;
        }

        private Button CreateMiniButton(string text, int x, int y, int w)
        {
            var btn = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, 23),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(30, 58, 95),
                Font = new Font("Microsoft YaHei UI", 7.8f),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
            return btn;
        }

        private CheckBox CreateCheck(string text, bool isChecked)
        {
            return new CheckBox
            {
                Text = text,
                Checked = isChecked,
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = new Font("Microsoft YaHei UI", 7.9f)
            };
        }

        private void InitDefaultTemplate()
        {
            try
            {
                string tpl = DrawingAndExportEngine.ResolveDrawingTemplate(_swApp, "");
                _txtTemplate.Text = tpl;
            }
            catch { }
        }

        public void SwitchToBomTabAndScan()
        {
            try
            {
                if (_tabs != null && _tabs.TabPages.Count > 1) _tabs.SelectedIndex = 1;
                TriggerScanProjectBom();
            }
            catch { }
        }

        // ==================== Tab 1 Actions (加工件出图) ====================

        public void TriggerScanActiveAssembly()
        {
            if (_isBusy) return;
            if (_tabs != null) _tabs.SelectedIndex = 0;
            SetBusy(true);
            try
            {
                bool onlyVis = _chkOnlyVisible.Checked;
                SetStatus(onlyVis ? "正在扫描当前总装【仅可见零件】，请稍候..." : "正在扫描当前总装【全部零件】，请稍候...");
                _progressBar.Style = ProgressBarStyle.Marquee;
                Application.DoEvents();

                _currentScan = ScannerEngine.ScanActiveDocument(_swApp, _cmbMaterial.Text, onlyVis, msg =>
                {
                    SetStatus(msg);
                    Application.DoEvents();
                });

                RefreshGridView();
                int fabCnt = _currentScan.Items.Count(i => i.Selected);
                string modeTag = onlyVis ? "[仅可见] " : "[全部] ";
                string vMsg = _currentScan.VirtualParts.Count > 0
                    ? string.Format("（另发现 {0} 个虚拟件）", _currentScan.VirtualParts.Count)
                    : "";
                SetStatus(string.Format("{0}扫描完成：共 {1} 种，已自动勾选 {2} 种加工件{3}", modeTag, _currentScan.Items.Count, fabCnt, vMsg));
            }
            catch (Exception ex)
            {
                SetStatus("扫描失败：" + ex.Message);
                MessageBox.Show(ex.Message, "COOL - 扫描提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _progressBar.Style = ProgressBarStyle.Continuous;
                _progressBar.Value = 0;
                SetBusy(false);
            }
        }

        public void TriggerScanFolder()
        {
            if (_isBusy) return;
            if (_tabs != null) _tabs.SelectedIndex = 0;
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "请选择存放 .SLDPRT / .STEP / .STP 加工件的文件夹";
                if (dlg.ShowDialog() != DialogResult.OK) return;

                SetBusy(true);
                try
                {
                    SetStatus("正在扫描文件夹：" + dlg.SelectedPath);
                    _progressBar.Style = ProgressBarStyle.Marquee;
                    Application.DoEvents();

                    _currentScan = ScannerEngine.ScanFolder(_swApp, dlg.SelectedPath, _cmbMaterial.Text, msg =>
                    {
                        SetStatus(msg);
                        Application.DoEvents();
                    });

                    RefreshGridView();
                    SetStatus(string.Format("文件夹扫描完成：共找到 {0} 个加工件（已全选）", _currentScan.Items.Count));
                }
                catch (Exception ex)
                {
                    SetStatus("扫描失败：" + ex.Message);
                    MessageBox.Show(ex.Message, "COOL - 扫描失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally
                {
                    _progressBar.Style = ProgressBarStyle.Continuous;
                    _progressBar.Value = 0;
                    SetBusy(false);
                }
            }
        }

        private void RefreshGridView()
        {
            _grid.Rows.Clear();
            _viewItems.Clear();
            if (_currentScan == null) { UpdateStatsLabel(); return; }

            int filterIdx = _cmbFilter.SelectedIndex;
            foreach (var it in _currentScan.Items)
            {
                bool match = true;
                if (filterIdx == 1) match = (it.Category == "钣金加工件" || it.Category == "机加加工件" || it.Category == "STEP加工件");
                else if (filterIdx == 2) match = (it.Category == "钣金加工件");
                else if (filterIdx == 3) match = (it.Category == "机加加工件" || it.Category == "STEP加工件");
                else if (filterIdx == 4) match = (it.Category == "型材焊件" || it.Category == "外部导入(待确认)");
                else if (filterIdx == 5) match = (it.Category == "标准外购件");

                if (!match) continue;
                _viewItems.Add(it);

                int rowIdx = _grid.Rows.Add(
                    it.Selected,
                    it.Name,
                    it.Category,
                    it.Quantity,
                    it.ThicknessText,
                    it.BBoxStr,
                    it.Material,
                    it.SurfaceFinish,
                    it.FeatureSummary
                );

                var row = _grid.Rows[rowIdx];
                if (it.Category == "钣金加工件")
                    row.DefaultCellStyle.BackColor = Color.FromArgb(239, 246, 255);
                else if (it.Category == "机加加工件" || it.Category == "STEP加工件")
                    row.DefaultCellStyle.BackColor = Color.FromArgb(236, 253, 245);
                else if (it.Category == "型材焊件" || it.Category == "外部导入(待确认)")
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 251, 235);
                else
                {
                    row.DefaultCellStyle.BackColor = Color.White;
                    row.DefaultCellStyle.ForeColor = Color.FromArgb(148, 163, 184);
                }
            }
            UpdateStatsLabel();
        }

        private void UpdateStatsLabel()
        {
            if (_currentScan == null || _currentScan.Items.Count == 0)
            {
                _lblStats.Text = "提示：点行高亮3D零件；材质/表面/数量可直接双击修改";
                return;
            }
            int sel = _currentScan.Items.Count(i => i.Selected);
            int sm = _currentScan.Items.Count(i => i.Selected && i.IsSheetMetal);
            int mach = sel - sm;
            _lblStats.Text = string.Format("已勾选 {0} / 共 {1} 项（钣金 {2} | 机加/其他 {3}）", sel, _currentScan.Items.Count, sm, mach);
        }

        private void SelectOnlyFabrication()
        {
            if (_currentScan == null) return;
            foreach (var it in _currentScan.Items)
                it.Selected = (it.Category == "钣金加工件" || it.Category == "机加加工件" || it.Category == "STEP加工件");
            RefreshGridView();
        }

        private void SetCurrentVisibleSelection(bool val)
        {
            if (_currentScan == null) return;
            foreach (var it in _viewItems) it.Selected = val;
            RefreshGridView();
        }

        private void ApplyMaterialToSelected()
        {
            if (_currentScan == null) return;
            string m = (_cmbMaterial.Text ?? "").Trim();
            string f = (_cmbFinish.Text ?? "").Trim();
            if (string.IsNullOrEmpty(m) && string.IsNullOrEmpty(f))
            {
                MessageBox.Show("请先在“材质”或“表面”下拉框里选择/输入工艺参数（如 6061-T6 铝合金 / 本色阳极氧化）。", "COOL", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            int cnt = 0;
            foreach (var it in _currentScan.Items)
            {
                if (it.Selected)
                {
                    if (!string.IsNullOrEmpty(m)) it.Material = m;
                    if (!string.IsNullOrEmpty(f)) it.SurfaceFinish = f;
                    cnt++;
                }
            }
            RefreshGridView();
            string desc = (!string.IsNullOrEmpty(m) ? "材质【" + m + "】" : "")
                        + (!string.IsNullOrEmpty(f) ? (string.IsNullOrEmpty(m) ? "" : " + ") + "表面【" + f + "】" : "");
            SetStatus(string.Format("已将 {0} 应用到 {1} 个已勾选零件", desc, cnt));
        }

        private void BrowseTemplate()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 SolidWorks 工程图模板 (.drwdot)";
                dlg.Filter = "SolidWorks 工程图模板 (*.drwdot)|*.drwdot|所有文件 (*.*)|*.*";
                if (!string.IsNullOrEmpty(_txtTemplate.Text) && Directory.Exists(Path.GetDirectoryName(_txtTemplate.Text)))
                    dlg.InitialDirectory = Path.GetDirectoryName(_txtTemplate.Text);
                if (dlg.ShowDialog() == DialogResult.OK)
                    _txtTemplate.Text = dlg.FileName;
            }
        }

        private void Grid_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void Grid_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _viewItems.Count) return;
            var it = _viewItems[e.RowIndex];
            string col = _grid.Columns[e.ColumnIndex].Name;
            object val = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value;

            if (col == "colSel")
            {
                it.Selected = Convert.ToBoolean(val);
                UpdateStatsLabel();
            }
            else if (col == "colQty")
            {
                int q;
                if (int.TryParse(Convert.ToString(val), out q) && q > 0) it.Quantity = q;
                else _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value = it.Quantity;
            }
            else if (col == "colMat")
            {
                it.Material = Convert.ToString(val ?? "").Trim();
            }
            else if (col == "colFinish")
            {
                it.SurfaceFinish = Convert.ToString(val ?? "").Trim();
            }
        }

        private void Grid_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _viewItems.Count) return;
            if (_currentScan != null && _currentScan.IsFromAssembly)
            {
                ScannerEngine.HighlightComponentInViewport(_swApp, _viewItems[e.RowIndex]);
            }
        }

        private void RunCopySelected()
        {
            if (_isBusy || _currentScan == null) return;
            var sel = _currentScan.Items.Where(i => i.Selected).ToList();
            if (sel.Count == 0)
            {
                MessageBox.Show("请先勾选需要提取的零件。", "COOL", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                int copied;
                string outDir = ScannerEngine.CopySelectedPartsToFolder(_currentScan.Items, _currentScan.SourceRootDir, _currentScan.SourceName, out copied);
                SetStatus(string.Format("已提取 {0} 个零件副本到：{1}", copied, outDir));
                if (MessageBox.Show(string.Format("已成功复制 {0} 个已勾选零件副本（附带发加工厂清单和数量表）！\r\n\r\n目录：{1}\r\n\r\n是否立即打开文件夹？", copied, outDir),
                    "COOL - 提取完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    Process.Start("explorer.exe", "\"" + outDir + "\"");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("提取副本失败：" + ex.Message, "COOL", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RunExportSelected()
        {
            if (_isBusy) return;
            if (_currentScan == null || _currentScan.Items.Count == 0)
            {
                MessageBox.Show("请先点击上方【一键扫描当前总装】或【扫描文件夹】。", "COOL", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var selected = _currentScan.Items.Where(i => i.Selected).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("当前没有勾选任何零件，请先在表格左侧打勾。", "COOL", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var opts = new ExportOptions
            {
                ExportSheetMetalDxf = _chkDxf.Checked,
                DxfIncludeBendLines = _chkBendLines.Checked,
                DxfGroupByThickness = true,
                ExportMachinedStep = _chkStep.Checked,
                ExportSldDrw = _chkSldDrw.Checked,
                ExportPdf = _chkPdf.Checked,
                ExportDwg = _chkDwg.Checked,
                AutoDimGeometry = _chkAutoDim.Checked,
                InsertNativeHoleCallouts = _chkAutoDim.Checked,
                AutoOptimizeScale = true,
                AddTechRequirements = _chkTechNote.Checked,
                AddHeaderInfoNote = true,
                UseFirstAngle = true,
                ShowHiddenLines = _chkHiddenLines.Checked,
                IsoShowHiddenLines = _chkIsoHiddenLines.Checked,
                CustomDrwTemplate = (_txtTemplate.Text ?? "").Trim(),
                DefaultMaterial = (_cmbMaterial.Text ?? "").Trim(),
                DefaultSurfaceFinish = (_cmbFinish.Text ?? "").Trim()
            };

            int smCnt = selected.Count(i => i.IsSheetMetal);
            int machCnt = selected.Count - smCnt;
            if (MessageBox.Show(
                string.Format("准备批量导出 {0} 个已勾选零件（钣金 {1} 个，机加/其他 {2} 个）。\r\n\r\n确认开始吗？", selected.Count, smCnt, machCnt),
                "COOL - 确认批量出图", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            _cancelRequested = false;
            SetBusy(true);
            _progressBar.Minimum = 0;
            _progressBar.Maximum = selected.Count;
            _progressBar.Value = 0;

            try
            {
                ExportSummary sum = DrawingAndExportEngine.RunBatchExport(
                    _swApp, _currentScan, selected, opts,
                    () => _cancelRequested,
                    (cur, total, msg) =>
                    {
                        _progressBar.Value = Math.Min(cur, _progressBar.Maximum);
                        SetStatus(msg);
                        Application.DoEvents();
                    });

                RefreshGridView();
                string title = sum.WasCancelled ? "COOL - 已停止（部分完成）" : "COOL - 批量出图完成";
                string resultMsg = string.Format(
                    "{0}\r\n====================================\r\n" +
                    "钣金展开 DXF ：成功 {1} / 失败 {2}\r\n" +
                    "机加 3D STEP ：成功 {3} / 失败 {4}\r\n" +
                    "工程图 SLDDRW：成功 {5} / 失败 {6}\r\n" +
                    "自动标注尺寸 ：共标注 {7} 处\r\n" +
                    "工程图 PDF   ：成功 {8} / 失败 {9}\r\n" +
                    "工程图 DWG   ：成功 {10} / 失败 {11}\r\n" +
                    "====================================\r\n" +
                    "输出目录：{12}\r\n\r\n是否立即打开输出文件夹查看？",
                    sum.WasCancelled ? "用户已取消，已完成部分如下：" : "全部出图与自动标注完成！",
                    sum.OkDxf, sum.FailDxf, sum.OkStep, sum.FailStep,
                    sum.OkDrw, sum.FailDrw, sum.TotalDimsAdded,
                    sum.OkPdf, sum.FailPdf, sum.OkDwg, sum.FailDwg,
                    sum.OutputRoot);

                SetStatus("完成：" + sum.OutputRoot);
                if (MessageBox.Show(resultMsg, title, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    Process.Start("explorer.exe", "\"" + sum.OutputRoot + "\"");
                }
            }
            catch (Exception ex)
            {
                SetStatus("导出出错：" + ex.Message);
                MessageBox.Show("导出过程中发生错误：\r\n" + ex.Message, "COOL - 错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        // ==================== Tab 2 Actions (全项目BOM检索 & Excel导出) ====================

        public void TriggerScanProjectBom()
        {
            if (_isBusy) return;
            SetBusy(true);
            try
            {
                bool onlyVis = _chkBomOnlyVisible.Checked;
                SetStatus(onlyVis ? "正在全项目检索【仅可见组件】，统计螺栓与全部物料..." : "正在全项目检索【全部组件】，统计螺栓与全部物料...");
                _progressBar.Style = ProgressBarStyle.Marquee;
                Application.DoEvents();

                _currentBom = ProjectBomEngine.ScanActiveProjectBom(_swApp, onlyVis, msg =>
                {
                    SetStatus(msg);
                    Application.DoEvents();
                });

                RefreshBomGrid();

                int totalKinds = _currentBom.Items.Count;
                int totalQty = _currentBom.Items.Sum(i => i.Quantity);
                int fastKinds = _currentBom.Items.Count(i => i.IsFastener);
                int fastQty = _currentBom.Items.Where(i => i.IsFastener).Sum(i => i.Quantity);
                SetStatus(string.Format("检索完成：共 {0} 种 / {1} 件（其中螺栓/紧固件 {2} 种，共 {3} 颗）", totalKinds, totalQty, fastKinds, fastQty));
            }
            catch (Exception ex)
            {
                SetStatus("项目检索失败：" + ex.Message);
                MessageBox.Show(ex.Message, "COOL - 项目检索提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _progressBar.Style = ProgressBarStyle.Continuous;
                _progressBar.Value = 0;
                SetBusy(false);
            }
        }

        private void RefreshBomGrid()
        {
            _gridBom.Rows.Clear();
            _bomViewItems.Clear();

            if (_currentBom == null || _currentBom.Items.Count == 0)
            {
                _lblBomSummary.Text = "点上方蓝色按钮【一键检索项目全部物料】，即可自动分类统计螺栓规格/长度/颗数并导出Excel";
                return;
            }

            string selectedCat = _cmbBomCat.SelectedIndex > 0 ? Convert.ToString(_cmbBomCat.SelectedItem) : "";
            string kw = (_txtBomSearch.Text ?? "").Trim();

            foreach (var it in _currentBom.Items)
            {
                if (!string.IsNullOrEmpty(selectedCat) && it.Category != selectedCat) continue;
                if (!string.IsNullOrEmpty(kw))
                {
                    bool hit = (it.Name ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.SubType ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.ThreadSize ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.LengthText ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.StandardOrModel ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.FullSpec ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.SubAssemblyUsage ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) continue;
                }

                _bomViewItems.Add(it);
                int rIdx = _gridBom.Rows.Add(
                    it.SubType,
                    string.IsNullOrEmpty(it.ThreadSize) ? "-" : it.ThreadSize,
                    string.IsNullOrEmpty(it.LengthText) ? "-" : (it.LengthText + "mm"),
                    it.Quantity,
                    it.Name,
                    it.StandardOrModel,
                    it.Category,
                    it.SubAssemblyUsage,
                    it.BBoxStr,
                    it.Note
                );

                var row = _gridBom.Rows[rIdx];
                if (it.Category == ProjectBomEngine.CAT_FASTENER)
                    row.DefaultCellStyle.BackColor = Color.FromArgb(239, 246, 255);      // Soft Blue
                else if (it.Category == ProjectBomEngine.CAT_SHEETMETAL || it.Category == ProjectBomEngine.CAT_MACHINED)
                    row.DefaultCellStyle.BackColor = Color.FromArgb(236, 253, 245);      // Soft Green
                else if (it.Category == ProjectBomEngine.CAT_ELECTRICAL)
                    row.DefaultCellStyle.BackColor = Color.FromArgb(254, 249, 195);      // Soft Yellow
                else if (it.Category == ProjectBomEngine.CAT_PNEUMATIC || it.Category == ProjectBomEngine.CAT_TRANSMISSION)
                    row.DefaultCellStyle.BackColor = Color.FromArgb(245, 243, 255);      // Soft Indigo
                else
                    row.DefaultCellStyle.BackColor = Color.White;
            }

            int totalKinds = _currentBom.Items.Count;
            int totalQty = _currentBom.Items.Sum(x => x.Quantity);
            int fastKinds = _currentBom.Items.Count(x => x.IsFastener);
            int fastQty = _currentBom.Items.Where(x => x.IsFastener).Sum(x => x.Quantity);
            int fabKinds = _currentBom.Items.Count(x => x.Category == ProjectBomEngine.CAT_SHEETMETAL || x.Category == ProjectBomEngine.CAT_MACHINED);
            int stdKinds = _currentBom.Items.Count(x => x.Category == ProjectBomEngine.CAT_PNEUMATIC || x.Category == ProjectBomEngine.CAT_TRANSMISSION);
            int elecKinds = _currentBom.Items.Count(x => x.Category == ProjectBomEngine.CAT_ELECTRICAL);

            _lblBomSummary.Text = string.Format(
                "当前显示 {0} 种({1}件) ｜ 紧固件 {2}种({3}颗) ｜ 加工件 {4}种 ｜ 气动传动 {5}种 ｜ 电气 {6}种（总 {7}种/{8}件）",
                _bomViewItems.Count, _bomViewItems.Sum(x => x.Quantity), fastKinds, fastQty, fabKinds, stdKinds, elecKinds, totalKinds, totalQty);
        }

        private void GridBom_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _bomViewItems.Count) return;
            var it = _bomViewItems[e.RowIndex];
            if (!string.IsNullOrEmpty(it.ComponentName))
            {
                ScannerEngine.HighlightComponentInViewport(_swApp, new PartItem { ComponentName = it.ComponentName });
            }
        }

        private void GridBom_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _bomViewItems.Count) return;
            if (_gridBom.Columns[e.ColumnIndex].Name == "bNote")
            {
                _bomViewItems[e.RowIndex].Note = Convert.ToString(_gridBom.Rows[e.RowIndex].Cells[e.ColumnIndex].Value ?? "").Trim();
            }
        }

        private void RunExportFullBomExcel()
        {
            if (_isBusy) return;
            if (_currentBom == null || _currentBom.Items.Count == 0)
            {
                MessageBox.Show("请先点击上方【一键检索项目全部物料】。", "COOL", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string defaultName = string.Format("COOL_项目全分类BOM_{0}_{1:yyyyMMdd_HHmm}.xlsx",
                ScannerEngine.SanitizeFileName(_currentBom.ProjectName), DateTime.Now);

            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "保存全项目分类 BOM Excel 表格";
                dlg.Filter = "Excel 工作簿 (*.xlsx)|*.xlsx";
                dlg.FileName = defaultName;
                if (!string.IsNullOrEmpty(_currentBom.SourceRootDir) && Directory.Exists(_currentBom.SourceRootDir))
                    dlg.InitialDirectory = _currentBom.SourceRootDir;
                if (dlg.ShowDialog() != DialogResult.OK) return;

                try
                {
                    string outFile = XlsxExporter.ExportFullProjectBomExcel(_currentBom, dlg.FileName);
                    SetStatus("已导出全项目分类 Excel：" + outFile);
                    if (MessageBox.Show(
                        string.Format("全项目分类 BOM Excel 已导出成功！\r\n\r\n包含 8 个自动分表：\r\n" +
                        "1. 项目总览汇总\r\n2. 紧固件明细(螺栓/螺母/垫片)\r\n3. 紧固件按M规格汇总\r\n" +
                        "4. 加工件清单(钣金+机加)\r\n5. 气动与传动标准件\r\n6. 电气与传感元件\r\n" +
                        "7. 型材与外框结构\r\n8. 全项目总BOM明细\r\n\r\n路径：{0}\r\n\r\n是否立即打开 Excel 查看？", outFile),
                        "COOL - 导出成功", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    {
                        Process.Start(outFile);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("导出 Excel 失败：\r\n" + ex.Message, "COOL", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void RunExportFastenerExcel()
        {
            if (_isBusy) return;
            if (_currentBom == null || _currentBom.Items.Count == 0)
            {
                MessageBox.Show("请先点击上方【一键检索项目全部物料】。", "COOL", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var fastCount = _currentBom.Items.Count(i => i.IsFastener);
            if (fastCount == 0)
            {
                MessageBox.Show("当前检索结果中未发现螺栓/螺钉/螺母/垫片等紧固件。", "COOL", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string defaultName = string.Format("COOL_紧固件螺栓采购表_{0}_{1:yyyyMMdd_HHmm}.xlsx",
                ScannerEngine.SanitizeFileName(_currentBom.ProjectName), DateTime.Now);

            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "保存紧固件(螺栓/螺母/垫片)采购 Excel 表格";
                dlg.Filter = "Excel 工作簿 (*.xlsx)|*.xlsx";
                dlg.FileName = defaultName;
                if (!string.IsNullOrEmpty(_currentBom.SourceRootDir) && Directory.Exists(_currentBom.SourceRootDir))
                    dlg.InitialDirectory = _currentBom.SourceRootDir;
                if (dlg.ShowDialog() != DialogResult.OK) return;

                try
                {
                    string outFile = XlsxExporter.ExportFastenersOnlyExcel(_currentBom, dlg.FileName);
                    SetStatus("已导出紧固件采购 Excel：" + outFile);
                    if (MessageBox.Show(
                        string.Format("紧固件采购表已导出成功！（共 {0} 种规格，总计 {1} 颗，含按M规格汇总与+10%建议余量）\r\n\r\n路径：{2}\r\n\r\n是否立即打开 Excel 查看？",
                            fastCount, _currentBom.Items.Where(x => x.IsFastener).Sum(x => x.Quantity), outFile),
                        "COOL - 导出成功", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    {
                        Process.Start(outFile);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("导出紧固件 Excel 失败：\r\n" + ex.Message, "COOL", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            _btnScanAsm.Enabled = !busy;
            _btnScanFolder.Enabled = !busy;
            _btnExport.Enabled = !busy;
            _btnCopyParts.Enabled = !busy;
            _btnStop.Enabled = busy;
            _grid.Enabled = !busy;
            _btnScanBom.Enabled = !busy;
            _btnExportFullExcel.Enabled = !busy;
            _btnExportFastenerExcel.Enabled = !busy;
            _gridBom.Enabled = !busy;
        }

        private void SetStatus(string text)
        {
            _lblStatus.Text = text;
            try
            {
                IFrame f = _swApp.Frame() as IFrame;
                if (f != null) f.SetStatusBarText("COOL: " + text);
            }
            catch { }
        }
    }
}
