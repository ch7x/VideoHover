using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;

namespace VideoHover
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 3 && args[0] == "--verify")
            {
                var sample = new Clip(new FileInfo(args[1]), args[2]);
                sample.GenerateCover(CancellationToken.None);
                sample.GeneratePreview(CancellationToken.None);
                return File.Exists(sample.Cover) && Enumerable.Range(0, Clip.PreviewCount).All(index => File.Exists(sample.PreviewPath(index))) ? 0 : 1;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Gallery());
            return 0;
        }
    }

    internal sealed class Clip
    {
        internal static readonly string Data = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoHover");
        private readonly string cache;
        internal readonly string FilePath;
        internal readonly string Folder;
        internal const int PreviewCount = 6;
        internal string Cover { get { return Path.Combine(cache, "cover.jpg"); } }

        internal Clip(FileInfo file, string root)
        {
            FilePath = file.FullName;
            Folder = file.DirectoryName.Length <= root.Length ? "" : file.DirectoryName.Substring(root.Length).TrimStart('\\');
            string identity = file.FullName + "\n" + file.Length + "\n" + file.LastWriteTimeUtc.Ticks;
            using (var hash = SHA256.Create())
                cache = Path.Combine(Data, "frames-v1", BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-", ""));
        }

        internal string PreviewPath(int index) { return Path.Combine(cache, "preview-v2-" + (index + 1) + ".gif"); }

        internal static string Binary(string name)
        {
            return Path.Combine(Path.GetDirectoryName(typeof(Clip).Assembly.Location), name + ".exe");
        }

        private static string Run(string tool, string arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var start = new ProcessStartInfo(Binary(tool), arguments) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var elapsed = Stopwatch.StartNew();
                try
                {
                    while (!process.WaitForExit(100))
                    {
                        token.ThrowIfCancellationRequested();
                        if (elapsed.Elapsed.TotalSeconds > 15) return null;
                    }
                    return process.ExitCode == 0 ? output.GetAwaiter().GetResult() : null;
                }
                finally
                {
                    if (!process.HasExited)
                    {
                        try { process.Kill(); process.WaitForExit(1000); } catch (InvalidOperationException) { }
                    }
                }
            }
        }

        private double Duration(CancellationToken token)
        {
            string result = Run("ffprobe", "-v quiet -protocol_whitelist file -show_entries format=duration -of csv=p=0 \"" + FilePath + "\"", token);
            double seconds;
            return double.TryParse(result, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)
                && seconds > 0 && !double.IsInfinity(seconds) ? seconds : 0;
        }

        private bool Capture(string target, double position, string outputOptions, CancellationToken token)
        {
            if (File.Exists(target)) return true;
            Directory.CreateDirectory(cache);
            string temporary = Path.Combine(cache, Guid.NewGuid().ToString("N") + Path.GetExtension(target));
            try
            {
                string arguments = "-nostdin -v quiet -protocol_whitelist file -threads 2 -ss "
                    + position.ToString("0.000", CultureInfo.InvariantCulture) + " -i \"" + FilePath
                    + "\" -an -sn " + outputOptions + " \"" + temporary + "\"";
                if (Run("ffmpeg", arguments, token) == null || !File.Exists(temporary) || new FileInfo(temporary).Length == 0) return false;
                try { File.Move(temporary, target); }
                catch (IOException) { if (!File.Exists(target)) throw; }
                return true;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        internal void GenerateCover(CancellationToken token)
        {
            const string options = "-map 0:V:0 -frames:v 1 -vf \"scale=384:216:force_original_aspect_ratio=decrease:force_divisible_by=2,setsar=1\" -threads 1 -q:v 4 -update 1";
            if (!File.Exists(Cover) && !Capture(Cover, Duration(token) * 0.18, options, token))
                Capture(Cover, 0, options, token);
        }

        internal void GeneratePreview(CancellationToken token)
        {
            if (Enumerable.Range(0, PreviewCount).All(index => File.Exists(PreviewPath(index)))) return;
            double seconds = Duration(token);
            if (seconds <= 0) return;
            double interval = seconds / PreviewCount;
            double length = Math.Min(2, interval);
            double fps = Math.Max(12, Math.Min(30, 1 / length));
            string filters = "fps=" + fps.ToString("0.###", CultureInfo.InvariantCulture)
                + ",trim=duration=" + length.ToString("0.######", CultureInfo.InvariantCulture)
                + ",scale=320:180:force_original_aspect_ratio=decrease:force_divisible_by=2,setsar=1"
                + ",split[frames][colors];[colors]palettegen[palette];[frames][palette]paletteuse";
            string options = "-filter_complex_threads 2 -filter_complex \"[0:V:0]" + filters
                + "[preview]\" -map \"[preview]\" -threads 1 -loop -1";
            for (int index = 0; index < PreviewCount; index++)
                Capture(PreviewPath(index), interval * index, options, token);
        }
    }

    internal sealed class Categories
    {
        private readonly string path;
        private Dictionary<string, string> assignments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal Categories(string path) { this.path = path; }

        private Dictionary<string, string> Read()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return result;
            var root = XElement.Load(path);
            if (root.Name != "categories") throw new InvalidDataException("分类文件格式无效。");
            foreach (var entry in root.Elements("video"))
            {
                var file = (string)entry.Attribute("path");
                var category = (string)entry.Attribute("category");
                if (string.IsNullOrWhiteSpace(file) || string.IsNullOrWhiteSpace(category))
                    throw new InvalidDataException("分类文件包含无效的记录。");
                result[file] = category;
            }
            return result;
        }

        internal void Load() { assignments = Read(); }

        internal string Get(string file)
        {
            string category;
            return assignments.TryGetValue(file, out category) ? category : "";
        }

        internal string[] Names()
        {
            return assignments.Values.Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        internal void Set(IEnumerable<string> files, string name)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var updated = Read();
                name = name.Trim();
                string canonical = updated.Values.FirstOrDefault(existing => string.Equals(existing, name, StringComparison.OrdinalIgnoreCase)) ?? name;
                foreach (string file in files)
                {
                    if (name.Length == 0) updated.Remove(file);
                    else updated[file] = canonical;
                }
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    new XElement("categories", updated.Select(entry => new XElement("video",
                        new XAttribute("path", entry.Key), new XAttribute("category", entry.Value)))).Save(temporary);
                    if (File.Exists(path)) File.Replace(temporary, path, null);
                    else File.Move(temporary, path);
                    assignments = updated;
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
        }
    }

    internal sealed class Gallery : Form
    {
        private static readonly Color Surface = Color.White;
        private static readonly Color Background = Color.FromArgb(246, 248, 250);
        private static readonly Color Sidebar = Color.FromArgb(235, 240, 245);
        private static readonly Color TextColor = Color.FromArgb(24, 38, 56);
        private static readonly Color Muted = Color.FromArgb(73, 90, 112);
        private static readonly Color Accent = Color.FromArgb(26, 79, 156);
        private static readonly Color SelectedSurface = Color.FromArgb(217, 233, 255);
        private const int PageSize = 28;
        private static readonly HashSet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".mp4", ".mkv", ".mov", ".avi", ".webm", ".m4v", ".wmv", ".mpeg", ".mpg", ".ts", ".m2ts", ".flv", ".3gp", ".mts", ".vob"
        };
        private readonly FlowLayoutPanel wall = new FlowLayoutPanel();
        private readonly TextBox search = new TextBox();
        private readonly ListBox categoryFilter = new ListBox();
        private readonly Categories categories = new Categories(Path.Combine(Clip.Data, "categories.xml"));
        private readonly HashSet<string> selection = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Label sectionTitle = new Label();
        private readonly Label empty = new Label();
        private readonly Label selectionCount = new Label();
        private readonly Button selectPage = MakeButton("全选本页", false);
        private readonly Button clearSelection = MakeButton("清空选择", false);
        private readonly Button batchEdit = MakeButton("批量归类", true);
        private bool refreshingCategories;
        private readonly Label location = new Label();
        private readonly Label status = new Label();
        private readonly Button previous = MakeButton("上一页", false);
        private readonly Button next = MakeButton("下一页", false);
        private readonly System.Windows.Forms.Timer rotation = new System.Windows.Forms.Timer { Interval = 45 };
        private readonly System.Windows.Forms.Timer hoverDelay = new System.Windows.Forms.Timer { Interval = 170 };
        private readonly System.Windows.Forms.Timer searchDelay = new System.Windows.Forms.Timer { Interval = 180 };
        private CancellationTokenSource scanWork;
        private CancellationTokenSource pageWork;
        private CancellationTokenSource previewWork;
        private List<Clip> clips = new List<Clip>();
        private Card hovered;
        private readonly Stopwatch playback = new Stopwatch();
        private int previewIndex;
        private int previewMilliseconds;
        private bool previewReady;
        private int page;
        private bool scanning;

        internal Gallery()
        {
            Text = "掠影 · 本地视频墙";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1240, 760);
            MinimumSize = new Size(980, 520);
            Font = new Font("Microsoft YaHei UI", 10);
            BackColor = Background;
            ForeColor = TextColor;

            DoubleBuffered = true;
            wall.Dock = DockStyle.Fill;
            wall.AutoScroll = true;
            wall.Padding = new Padding(24, 7, 14, 16);
            wall.BackColor = Background;
            wall.MouseEnter += delegate { EndHover(); };

            var sidebar = new Panel { Dock = DockStyle.Left, Width = 212, BackColor = Sidebar, Padding = new Padding(16, 0, 16, 16) };
            var branding = new Panel { Dock = DockStyle.Top, Height = 120 };
            var mark = new Panel { Bounds = new Rectangle(5, 25, 4, 35), BackColor = Accent };
            var heading = new Label { Text = "掠影", AutoSize = true, Font = new Font(Font.FontFamily, 22, FontStyle.Bold), Location = new Point(16, 20) };
            var categoryLabel = new Label { Text = "视频分类", AutoSize = true, ForeColor = Muted, Location = new Point(7, 89) };
            branding.Controls.AddRange(new Control[] { mark, heading, categoryLabel });
            var choose = MakeButton("打开文件夹", true);
            choose.Dock = DockStyle.Bottom;
            choose.Click += delegate { ChooseFolder(); };
            categoryFilter.Dock = DockStyle.Fill;
            categoryFilter.BorderStyle = BorderStyle.None;
            categoryFilter.BackColor = Sidebar;
            categoryFilter.ForeColor = ForeColor;
            categoryFilter.DrawMode = DrawMode.OwnerDrawFixed;
            categoryFilter.ItemHeight = 43;
            categoryFilter.IntegralHeight = false;
            categoryFilter.AccessibleName = "按分类筛选";
            categoryFilter.DrawItem += DrawCategory;
            categoryFilter.SelectedIndexChanged += delegate { if (!refreshingCategories) { page = 0; RenderPage(); } };
            sidebar.Controls.AddRange(new Control[] { categoryFilter, branding, choose });

            var main = new Panel { Dock = DockStyle.Fill };
            var header = new Panel { Dock = DockStyle.Top, Height = 108, Padding = new Padding(24, 0, 24, 0) };
            sectionTitle.Bounds = new Rectangle(24, 16, 380, 48);
            sectionTitle.Font = new Font(Font.FontFamily, 24, FontStyle.Bold);
            sectionTitle.AutoEllipsis = true;
            var searchBox = new Panel { Size = new Size(222, 38), BackColor = Sidebar, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            searchBox.Location = new Point(header.ClientSize.Width - 246, 34);
            var searchLabel = new Label { Text = "搜索", ForeColor = Muted, Bounds = new Rectangle(10, 8, 39, 23) };
            search.BackColor = Sidebar;
            search.ForeColor = ForeColor;
            search.BorderStyle = BorderStyle.None;
            search.SetBounds(52, 9, 157, 24);
            search.AccessibleName = "搜索文件名";
            search.TextChanged += delegate { searchDelay.Stop(); searchDelay.Start(); };
            searchBox.Controls.AddRange(new Control[] { searchLabel, search });
            location.Bounds = new Rectangle(26, 72, header.ClientSize.Width - 50, 25);
            location.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            location.ForeColor = Muted;
            location.AutoEllipsis = true;
            location.Text = "尚未打开视频文件夹";
            header.Controls.AddRange(new Control[] { sectionTitle, location, searchBox });

            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, BackColor = Sidebar, WrapContents = false, Padding = new Padding(21, 8, 0, 0) };
            footer.Paint += delegate(object sender, PaintEventArgs paint) {
                using (var pen = new Pen(Color.FromArgb(188, 201, 218))) paint.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            status.AutoSize = true;
            status.Margin = new Padding(10, 10, 14, 0);
            status.ForeColor = Muted;
            selectionCount.AutoSize = true;
            selectionCount.ForeColor = Accent;
            selectionCount.Margin = new Padding(12, 10, 0, 0);
            previous.Enabled = next.Enabled = false;
            previous.Click += delegate { page--; RenderPage(); };
            next.Click += delegate { page++; RenderPage(); };
            selectPage.Click += delegate { foreach (Card card in wall.Controls.OfType<Card>()) selection.Add(card.Clip.FilePath); RefreshSelection(); };
            clearSelection.Click += delegate { selection.Clear(); RefreshSelection(); };
            batchEdit.Click += delegate { if (selection.Count > 0) EditCategory(selection.ToArray(), true); };
            footer.Controls.AddRange(new Control[] { previous, next, status, selectPage, clearSelection, batchEdit, selectionCount });
            empty.Dock = DockStyle.Fill;
            empty.TextAlign = ContentAlignment.MiddleCenter;
            empty.Font = new Font(Font.FontFamily, 15);
            empty.ForeColor = Muted;
            empty.Text = "打开文件夹，浏览本地视频";
            main.Controls.AddRange(new Control[] { wall, empty, header, footer });
            wall.Visible = false;
            Controls.AddRange(new Control[] { main, sidebar });
            RefreshCategories();
            RefreshSelection();

            rotation.Tick += delegate { AdvancePreview(); };
            hoverDelay.Tick += async delegate { hoverDelay.Stop(); await PreviewHovered(); };
            searchDelay.Tick += delegate { searchDelay.Stop(); page = 0; RenderPage(); };
            FormClosing += delegate {
                searchDelay.Stop();
                EndHover();
                Cancel(ref pageWork);
                Cancel(ref scanWork);
            };
            Disposed += delegate { rotation.Dispose(); hoverDelay.Dispose(); searchDelay.Dispose(); };
            Shown += async delegate {
                try { categories.Load(); RefreshCategories(); }
                catch (Exception error)
                {
                    if (!(error is IOException || error is UnauthorizedAccessException || error is System.Xml.XmlException)) throw;
                    MessageBox.Show(this, "无法读取分类：" + error.Message, "掠影");
                }
                string preference = Path.Combine(Clip.Data, "last-folder.txt");
                try
                {
                    if (File.Exists(preference))
                    {
                        string saved = File.ReadAllText(preference);
                        if (Directory.Exists(saved)) await LoadFolder(saved);
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            };
        }

        private void RefreshCategories()
        {
            string name = categoryFilter.SelectedItem as string;
            refreshingCategories = true;
            categoryFilter.BeginUpdate();
            categoryFilter.Items.Clear();
            categoryFilter.Items.AddRange(new object[] { "全部分类", "未分类" });
            categoryFilter.Items.AddRange(categories.Names());
            categoryFilter.SelectedIndex = name == null ? 0 : Math.Max(0, categoryFilter.FindStringExact(name));
            categoryFilter.EndUpdate();
            refreshingCategories = false;
            sectionTitle.Text = (string)categoryFilter.SelectedItem;
        }

        private void DrawCategory(object sender, DrawItemEventArgs item)
        {
            if (item.Index < 0) return;
            bool active = (item.State & DrawItemState.Selected) != 0;
            using (var brush = new SolidBrush(active ? Accent : Sidebar)) item.Graphics.FillRectangle(brush, item.Bounds);
            var text = Rectangle.Inflate(item.Bounds, -12, 0);
            TextRenderer.DrawText(item.Graphics, (string)categoryFilter.Items[item.Index], Font, text,
                active ? Color.White : ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if ((item.State & DrawItemState.Focus) != 0) item.DrawFocusRectangle();
        }

        private void RefreshSelection()
        {
            foreach (Card card in wall.Controls.OfType<Card>()) card.RefreshSelection(selection.Contains(card.Clip.FilePath));
            selectPage.Enabled = wall.Controls.Count > 0;
            clearSelection.Enabled = batchEdit.Enabled = selection.Count > 0;
            selectionCount.Text = selection.Count == 0 ? "" : "已选 " + selection.Count + " 项";
        }

        private bool MatchesCategory(Clip clip)
        {
            return categoryFilter.SelectedIndex == 0 || string.Equals(categories.Get(clip.FilePath),
                categoryFilter.SelectedIndex == 1 ? "" : (string)categoryFilter.SelectedItem, StringComparison.OrdinalIgnoreCase);
        }

        private void EditCategory(string[] files, bool batch)
        {
            EndHover();
            using (var dialog = new Form { Text = batch ? "为 " + files.Length + " 个视频设置分类" : "设置分类", ClientSize = new Size(402, 150),
                StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                Font = Font, ShowInTaskbar = false, BackColor = Surface, ForeColor = ForeColor })
            {
                var label = new Label { Text = "输入新分类或选择已有分类", AutoSize = true, Location = new Point(16, 13) };
                var name = new ComboBox { Location = new Point(16, 44), Width = 370, MaxLength = 50, AccessibleName = "分类名称" };
                name.Items.AddRange(categories.Names());
                if (files.Length == 1) name.Text = categories.Get(files[0]);
                var save = MakeButton("保存", true);
                var cancel = MakeButton("取消", false);
                var remove = MakeButton("移出分类", false);
                remove.Location = new Point(13, 94);
                remove.Enabled = files.Any(file => categories.Get(file).Length > 0);
                save.Location = new Point(232, 94);
                cancel.Location = new Point(312, 94);
                cancel.DialogResult = DialogResult.Cancel;
                dialog.Controls.AddRange(new Control[] { label, name, remove, save, cancel });
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                dialog.ActiveControl = name;
                save.Click += delegate {
                    string value = name.Text.Trim();
                    if (value.Length == 0 || value == "全部分类" || value == "未分类")
                    {
                        MessageBox.Show(dialog, "请输入新的分类名称或选择已有分类。", "设置分类");
                        return;
                    }
                    if (SaveCategory(files, value, dialog)) dialog.DialogResult = DialogResult.OK;
                };
                remove.Click += delegate { if (SaveCategory(files, "", dialog)) dialog.DialogResult = DialogResult.OK; };
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    if (batch) selection.Clear();
                    RenderPage();
                }
            }
        }

        private bool SaveCategory(string[] files, string value, IWin32Window owner)
        {
            try { categories.Set(files, value); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is System.Xml.XmlException || error is ArgumentException)) throw;
                MessageBox.Show(owner, "无法保存分类：" + error.Message, "掠影");
                return false;
            }
            RefreshCategories();
            return true;
        }

        private static Button MakeButton(string title, bool primary)
        {
            var button = new Button { Text = title, AutoSize = true, Height = 35, FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Accent : Surface, ForeColor = primary ? Color.White : TextColor,
                Padding = new Padding(8, 0, 8, 0), Cursor = Cursors.Hand };
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(140, 158, 182);
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(20, 64, 130) : SelectedSurface;
            button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(16, 52, 106) : Color.FromArgb(200, 220, 249);
            button.EnabledChanged += delegate {
                button.BackColor = button.Enabled ? (primary ? Accent : Surface) : Background;
                button.FlatAppearance.BorderColor = button.Enabled && primary ? Accent : Color.FromArgb(140, 158, 182);
            };
            return button;
        }

        private static void Cancel(ref CancellationTokenSource work)
        {
            if (work == null) return;
            work.Cancel();
            work.Dispose();
            work = null;
        }

        private async void ChooseFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "选择存放视频的文件夹", ShowNewFolderButton = false })
                if (dialog.ShowDialog(this) == DialogResult.OK) await LoadFolder(dialog.SelectedPath);
        }

        private static List<Clip> FindClips(string root, CancellationToken token)
        {
            var found = new List<Clip>();
            var directories = new Stack<string>();
            directories.Push(root);
            while (directories.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var folder = new DirectoryInfo(directories.Pop());
                try
                {
                    foreach (FileInfo file in folder.EnumerateFiles())
                    {
                        token.ThrowIfCancellationRequested();
                        if (Extensions.Contains(file.Extension))
                        {
                            try { found.Add(new Clip(file, root)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                        }
                    }
                    foreach (DirectoryInfo child in folder.EnumerateDirectories())
                        if ((child.Attributes & FileAttributes.ReparsePoint) == 0) directories.Push(child.FullName);
                }
                catch (UnauthorizedAccessException) { if (folder.FullName.Equals(root, StringComparison.OrdinalIgnoreCase)) throw; }
                catch (IOException) { if (folder.FullName.Equals(root, StringComparison.OrdinalIgnoreCase)) throw; }
            }
            return found.OrderBy(clip => clip.FilePath, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private async Task LoadFolder(string root)
        {
            Cancel(ref scanWork);
            scanWork = new CancellationTokenSource();
            var token = scanWork.Token;
            root = new DirectoryInfo(root).FullName;
            scanning = true;
            clips.Clear();
            selection.Clear();
            location.Text = root;
            RenderPage();
            List<Clip> scannedClips;
            try { scannedClips = await Task.Run(() => FindClips(root, token), token); }
            catch (OperationCanceledException) { return; }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested) { scanning = false; empty.Text = "无法读取文件夹：" + error.Message; }
                return;
            }
            if (token.IsCancellationRequested) return;
            clips = scannedClips;
            scanning = false;
            try { Directory.CreateDirectory(Clip.Data); File.WriteAllText(Path.Combine(Clip.Data, "last-folder.txt"), root); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            page = 0;
            RenderPage();
        }

        private async void RenderPage()
        {
            EndHover();
            sectionTitle.Text = (string)categoryFilter.SelectedItem;
            Cancel(ref pageWork);
            pageWork = new CancellationTokenSource();
            var token = pageWork.Token;
            string query = search.Text.Trim();
            var matches = clips.Where(clip => MatchesCategory(clip) && Path.GetFileName(clip.FilePath).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            int pages = Math.Max(1, (matches.Count + PageSize - 1) / PageSize);
            page = Math.Max(0, Math.Min(page, pages - 1));
            previous.Enabled = page > 0;
            next.Enabled = page + 1 < pages;
            string summary = matches.Count + " 个视频 · " + (page + 1) + " / " + pages;
            status.Text = summary;
            var cards = matches.Skip(page * PageSize).Take(PageSize).Select(clip => new Card(clip, this)).ToArray();
            wall.SuspendLayout();
            foreach (Control control in wall.Controls.Cast<Control>().ToArray()) control.Dispose();
            wall.AutoScrollPosition = Point.Empty;
            wall.Controls.AddRange(cards);
            wall.ResumeLayout();
            empty.Text = scanning ? "正在查找视频…" : clips.Count == 0 ? "没有可显示的视频" : "这个分类或搜索没有匹配的视频";
            empty.Visible = cards.Length == 0;
            wall.Visible = cards.Length > 0;
            RefreshSelection();
            if (cards.Length == 0) return;
            if (!File.Exists(Clip.Binary("ffmpeg")) || !File.Exists(Clip.Binary("ffprobe")))
            {
                status.Text = "缺少抽帧组件，请将 ffmpeg.exe 和 ffprobe.exe 放回程序目录。";
                return;
            }
            foreach (Card card in cards)
            {
                if (!File.Exists(card.Clip.Cover))
                {
                    try { await Task.Run(() => card.Clip.GenerateCover(token), token); }
                    catch (OperationCanceledException) { return; }
                    catch (Exception) { }
                }
                if (token.IsCancellationRequested) return;
                if (hovered != card || !rotation.Enabled) card.ShowCover();
            }
        }

        private void BeginHover(Card card)
        {
            if (hovered == card) return;
            EndHover();
            hovered = card;
            hoverDelay.Start();
        }

        private void EndHover()
        {
            Cancel(ref previewWork);
            rotation.Stop();
            playback.Reset();
            hoverDelay.Stop();
            if (hovered != null && !hovered.IsDisposed) hovered.ShowCover();
            hovered = null;
        }

        private async Task PreviewHovered()
        {
            Card card = hovered;
            if (card == null || !File.Exists(Clip.Binary("ffmpeg")) || !File.Exists(Clip.Binary("ffprobe"))) return;
            previewWork = new CancellationTokenSource();
            var token = previewWork.Token;
            previewIndex = 0;
            previewMilliseconds = 0;
            previewReady = false;
            card.Caption.Text = "正在生成预览…";
            rotation.Start();
            AdvancePreview();
            try { await Task.Run(() => card.Clip.GeneratePreview(token), token); }
            catch (OperationCanceledException) { return; }
            catch (Exception) { }
            if (token.IsCancellationRequested || hovered != card) return;
            previewReady = true;
            AdvancePreview();
        }

        private void AdvancePreview()
        {
            if (hovered == null || playback.ElapsedMilliseconds < previewMilliseconds) return;
            for (int attempt = 0; attempt < Clip.PreviewCount; attempt++)
            {
                string path = hovered.Clip.PreviewPath(previewIndex);
                if (!File.Exists(path) && !previewReady)
                {
                    hovered.Caption.Text = "正在准备第 " + (previewIndex + 1) + " 段预览…";
                    return;
                }
                int playing = previewIndex;
                previewIndex = (previewIndex + 1) % Clip.PreviewCount;
                if (!File.Exists(path)) continue;
                int milliseconds = hovered.PlayPreview(path);
                if (milliseconds == 0) continue;
                previewMilliseconds = milliseconds;
                playback.Restart();
                hovered.Caption.Text = "预览 " + (playing + 1) + "/" + Clip.PreviewCount + " · 双击播放";
                return;
            }
            rotation.Stop();
            hovered.ShowCover();
            hovered.Caption.Text = "暂无预览 · 双击打开";
        }

        private static void OpenVideo(Clip clip)
        {
            try { Process.Start(new ProcessStartInfo(clip.FilePath) { UseShellExecute = true }); }
            catch (Exception error) { MessageBox.Show("无法打开视频：" + error.Message, "掠影"); }
        }

        private sealed class Card : Panel
        {
            internal readonly Clip Clip;
            internal readonly Label Caption;
            private readonly PictureBox picture;
            private readonly CheckBox selected;
            private readonly ContextMenuStrip actions = new ContextMenuStrip();
            private readonly string category;
            private string displayed;
            private Stream previewStream;

            internal Card(Clip clip, Gallery gallery)
            {
                Clip = clip;
                category = gallery.categories.Get(clip.FilePath);
                Size = new Size(226, 190);
                Margin = new Padding(0, 0, 14, 15);
                BackColor = Surface;
                Cursor = Cursors.Hand;
                picture = new PictureBox { Bounds = new Rectangle(2, 2, 222, 125), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(224, 231, 239) };
                string name = Path.GetFileNameWithoutExtension(clip.FilePath);
                var title = new Label { Text = name, UseMnemonic = false, AutoEllipsis = true, Bounds = new Rectangle(10, 132, 176, 25), TextAlign = ContentAlignment.MiddleLeft };
                Caption = new Label { UseMnemonic = false, AutoEllipsis = true, Bounds = new Rectangle(10, 158, 206, 22), ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft };
                selected = new CheckBox { Bounds = new Rectangle(190, 132, 26, 25), AccessibleName = "选择 " + name, Cursor = Cursors.Hand };
                selected.Checked = gallery.selection.Contains(clip.FilePath);
                selected.Click += delegate {
                    if (selected.Checked) gallery.selection.Add(clip.FilePath);
                    else gallery.selection.Remove(clip.FilePath);
                    gallery.RefreshSelection();
                };
                Controls.AddRange(new Control[] { picture, title, Caption, selected });
                AccessibleName = name;
                actions.Items.Add("设置分类…", null, delegate { gallery.BeginInvoke(new Action(() => gallery.EditCategory(new[] { Clip.FilePath }, false))); });
                actions.Items.Add("取消分类", null, delegate { gallery.BeginInvoke(new Action(() => {
                    if (gallery.SaveCategory(new[] { Clip.FilePath }, "", gallery)) gallery.RenderPage();
                })); }).Enabled = category.Length > 0;
                actions.Opening += delegate { gallery.EndHover(); };
                foreach (Control control in new Control[] { this, picture, title, Caption })
                {
                    control.ContextMenuStrip = actions;
                    control.MouseEnter += delegate { if (!actions.Visible) gallery.BeginHover(this); };
                    control.MouseLeave += delegate {
                        if (gallery.hovered == this && !RectangleToScreen(ClientRectangle).Contains(MousePosition)) gallery.EndHover();
                    };
                    control.MouseDoubleClick += delegate(object sender, MouseEventArgs mouse) { if (mouse.Button == MouseButtons.Left) OpenVideo(Clip); };
                }
                ShowCover();
            }

            internal void RefreshSelection(bool value)
            {
                selected.Checked = value;
                BackColor = value ? SelectedSurface : Surface;
            }

            internal void ShowCover()
            {
                ShowImage(Clip.Cover);
                string extension = Path.GetExtension(Clip.FilePath).TrimStart('.').ToUpperInvariant();
                Caption.Text = extension + (category.Length == 0 ? "" : " · " + category) + (Clip.Folder.Length == 0 ? "" : " · " + Clip.Folder);
            }

            internal int PlayPreview(string path)
            {
                MemoryStream stream = null;
                Image image = null;
                try
                {
                    stream = new MemoryStream(File.ReadAllBytes(path));
                    image = Image.FromStream(stream);
                    int duration = 0;
                    if (image.PropertyIdList.Contains(0x5100))
                    {
                        byte[] delays = image.GetPropertyItem(0x5100).Value;
                        int frames = image.GetFrameCount(System.Drawing.Imaging.FrameDimension.Time);
                        for (int index = 0; index < frames && index * 4 <= delays.Length - 4; index++)
                            duration += BitConverter.ToInt32(delays, index * 4) * 10;
                    }
                    ReplaceImage(image, stream);
                    displayed = path;
                    image = null;
                    stream = null;
                    return duration > 0 ? duration : 100;
                }
                catch (IOException) { return 0; }
                catch (ArgumentException) { return 0; }
                finally
                {
                    if (image != null) image.Dispose();
                    if (stream != null) stream.Dispose();
                }
            }

            private void ShowImage(string path)
            {
                if (displayed == path) return;
                Image image = null;
                try
                {
                    if (File.Exists(path))
                        using (var stream = File.OpenRead(path))
                        using (var decoded = Image.FromStream(stream)) image = new Bitmap(decoded);
                }
                catch (IOException) { }
                catch (ArgumentException) { }
                ReplaceImage(image, null);
                displayed = image == null ? null : path;
            }

            private void ReplaceImage(Image image, Stream stream)
            {
                Image previousImage = picture.Image;
                picture.Image = image;
                if (previousImage != null) previousImage.Dispose();
                if (previewStream != null) previewStream.Dispose();
                previewStream = stream;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    actions.Dispose();
                    ReplaceImage(null, null);
                }
                base.Dispose(disposing);
            }
        }
    }
}
