namespace GraphViewer;

partial class Form1
{
    private System.ComponentModel.IContainer components = null;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
            components.Dispose();
        base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    private void InitializeComponent()
    {
        _btnOpen        = new Button();
        _btnGraphMode   = new Button();
        _lblFile        = new Label();
        _pnlTop         = new Panel();
        _splitOuter     = new SplitContainer();  // list | center+right
        _splitInner     = new SplitContainer();  // canvas | detail
        _splitDetail    = new SplitContainer();  // info | tabs
        _listAssets     = new ListBox();
        _canvas         = new GraphCanvas();
        _grpInfo        = new GroupBox();
        _lblInfo        = new Label();
        _tabQueries     = new TabControl();
        _tabDeps        = new TabPage();
        _listDeps       = new ListBox();
        _tabDependents  = new TabPage();
        _listDependents = new ListBox();
        _tabTransitive  = new TabPage();
        _listTransitive = new ListBox();
        _tabImpact      = new TabPage();
        _listImpact     = new ListBox();

        _pnlTop.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)_splitOuter).BeginInit();
        _splitOuter.Panel1.SuspendLayout();
        _splitOuter.Panel2.SuspendLayout();
        _splitOuter.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)_splitInner).BeginInit();
        _splitInner.Panel1.SuspendLayout();
        _splitInner.Panel2.SuspendLayout();
        _splitInner.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)_splitDetail).BeginInit();
        _splitDetail.Panel1.SuspendLayout();
        _splitDetail.Panel2.SuspendLayout();
        _splitDetail.SuspendLayout();
        _grpInfo.SuspendLayout();
        _tabQueries.SuspendLayout();
        _tabDeps.SuspendLayout();
        _tabDependents.SuspendLayout();
        _tabTransitive.SuspendLayout();
        _tabImpact.SuspendLayout();
        SuspendLayout();

        // _pnlTop
        _pnlTop.Dock    = DockStyle.Top;
        _pnlTop.Height  = 40;
        _pnlTop.Padding = new Padding(6, 6, 6, 0);
        _pnlTop.Controls.Add(_lblFile);
        _pnlTop.Controls.Add(_btnGraphMode);
        _pnlTop.Controls.Add(_btnOpen);

        // _btnOpen
        _btnOpen.Text     = "Open JSON...";
        _btnOpen.AutoSize = true;
        _btnOpen.Dock     = DockStyle.Left;
        _btnOpen.Click   += BtnOpen_Click;

        // _btnGraphMode
        _btnGraphMode.Text     = "Code Graph";
        _btnGraphMode.AutoSize = true;
        _btnGraphMode.Dock     = DockStyle.Left;
        _btnGraphMode.Click   += BtnGraphMode_Click;

        // _lblFile
        _lblFile.Text      = "No file loaded";
        _lblFile.Dock      = DockStyle.Fill;
        _lblFile.TextAlign = ContentAlignment.MiddleLeft;
        _lblFile.Padding   = new Padding(8, 0, 0, 0);

        // _splitOuter  (asset list | canvas+detail)
        _splitOuter.Dock             = DockStyle.Fill;
        _splitOuter.SplitterDistance = 190;
        _splitOuter.Panel1.Controls.Add(_listAssets);
        _splitOuter.Panel2.Controls.Add(_splitInner);

        // _listAssets
        _listAssets.Dock                = DockStyle.Fill;
        _listAssets.Font                = new Font("Consolas", 9f);
        _listAssets.SelectedIndexChanged += ListAssets_SelectedIndexChanged;

        // _splitInner  (canvas | detail)  — vertical split
        _splitInner.Dock             = DockStyle.Fill;
        _splitInner.Orientation      = Orientation.Vertical;
        _splitInner.SplitterDistance = 640;
        _splitInner.Panel1.Controls.Add(_canvas);
        _splitInner.Panel2.Controls.Add(_splitDetail);

        // _canvas
        _canvas.Dock = DockStyle.Fill;

        // _splitDetail  (info | query tabs) — horizontal split
        _splitDetail.Dock             = DockStyle.Fill;
        _splitDetail.Orientation      = Orientation.Horizontal;
        _splitDetail.SplitterDistance = 110;
        _splitDetail.Panel1.Controls.Add(_grpInfo);
        _splitDetail.Panel2.Controls.Add(_tabQueries);

        // _grpInfo
        _grpInfo.Text = "Asset Info";
        _grpInfo.Dock = DockStyle.Fill;
        _grpInfo.Controls.Add(_lblInfo);

        // _lblInfo
        _lblInfo.Dock      = DockStyle.Fill;
        _lblInfo.Font      = new Font("Consolas", 9f);
        _lblInfo.Padding   = new Padding(4);

        // _tabQueries
        _tabQueries.Dock = DockStyle.Fill;
        _tabQueries.Controls.Add(_tabDeps);
        _tabQueries.Controls.Add(_tabDependents);
        _tabQueries.Controls.Add(_tabTransitive);
        _tabQueries.Controls.Add(_tabImpact);

        _tabDeps.Text       = "Dependencies"; _tabDeps.Controls.Add(_listDeps);
        _tabDependents.Text = "Dependents";   _tabDependents.Controls.Add(_listDependents);
        _tabTransitive.Text = "Transitive";   _tabTransitive.Controls.Add(_listTransitive);
        _tabImpact.Text     = "Impact Set";   _tabImpact.Controls.Add(_listImpact);

        foreach (var lb in new[] { _listDeps, _listDependents, _listTransitive, _listImpact })
        {
            lb.Dock = DockStyle.Fill;
            lb.Font = new Font("Consolas", 9f);
        }

        // Form
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize    = new Size(1280, 760);
        Text          = "Graph Viewer";
        Controls.Add(_splitOuter);
        Controls.Add(_pnlTop);

        _pnlTop.ResumeLayout(false);
        _pnlTop.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)_splitOuter).EndInit();
        _splitOuter.Panel1.ResumeLayout(false);
        _splitOuter.Panel2.ResumeLayout(false);
        _splitOuter.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)_splitInner).EndInit();
        _splitInner.Panel1.ResumeLayout(false);
        _splitInner.Panel2.ResumeLayout(false);
        _splitInner.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)_splitDetail).EndInit();
        _splitDetail.Panel1.ResumeLayout(false);
        _splitDetail.Panel2.ResumeLayout(false);
        _splitDetail.ResumeLayout(false);
        _grpInfo.ResumeLayout(false);
        _tabQueries.ResumeLayout(false);
        _tabDeps.ResumeLayout(false);
        _tabDependents.ResumeLayout(false);
        _tabTransitive.ResumeLayout(false);
        _tabImpact.ResumeLayout(false);
        ResumeLayout(false);
    }

    #endregion

    private Button _btnOpen;
    private Button _btnGraphMode;
    private Label _lblFile;
    private Panel _pnlTop;
    private SplitContainer _splitOuter;
    private SplitContainer _splitInner;
    private SplitContainer _splitDetail;
    private ListBox _listAssets;
    private GraphCanvas _canvas;
    private GroupBox _grpInfo;
    private Label _lblInfo;
    private TabControl _tabQueries;
    private TabPage _tabDeps;
    private TabPage _tabDependents;
    private TabPage _tabTransitive;
    private TabPage _tabImpact;
    private ListBox _listDeps;
    private ListBox _listDependents;
    private ListBox _listTransitive;
    private ListBox _listImpact;
}
