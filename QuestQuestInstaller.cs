
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QuestQuestInstaller
{
    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    public class MainForm : Form
    {
        private TextBox _txtPath;
        private Label _lblStatus;
        private Button _btnInstall;
        private Button _btnUninstall;
        private Button _btnBrowse;

        private static readonly string[] SubTargets = new string[] {
            "", @"Games\TrollBridge", @"Games\BlorbosParty", @"Games\HotelBotel"
        };
        private static readonly string[] ModNames = new string[] {
            "QuestQuest", "TrollBridge", "BlorbosParty", "HotelBotel"
        };
        private static readonly string[] ExeNames = new string[] {
            "QuestQuest", "TrollBridge", "BlorbosParty", "HotelBotel"
        };

        public MainForm()
        {
            this.Text = "《Quest Quest》简体中文汉化补丁 " + "v1.1.0" + " — 一键安装 / 卸载工具";
            this.ClientSize = new Size(620, 275);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            this.BackColor = Color.FromArgb(248, 249, 250);

            Label lblTitle = new Label();
            lblTitle.Text = "《Quest Quest 冒险冒险》四合一简体中文汉化工具";
            lblTitle.Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(33, 37, 41);
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(24, 20);
            this.Controls.Add(lblTitle);

            Label lblSub = new Label();
            lblSub.Text = "包含主启动器 + 巨魔桥(支持汉字/拼音/英文三栖输入) + 布洛波的派对 + 博特旅馆完整精翻";
            lblSub.ForeColor = Color.FromArgb(108, 117, 125);
            lblSub.AutoSize = true;
            lblSub.Location = new Point(26, 52);
            this.Controls.Add(lblSub);

            Label lblDir = new Label();
            lblDir.Text = "游戏安装根目录 (含 QuestQuest.exe)：";
            lblDir.AutoSize = true;
            lblDir.Location = new Point(26, 90);
            this.Controls.Add(lblDir);

            _txtPath = new TextBox();
            _txtPath.Location = new Point(26, 115);
            _txtPath.Size = new Size(455, 28);
            _txtPath.TextChanged += OnPathChanged;
            this.Controls.Add(_txtPath);

            _btnBrowse = new Button();
            _btnBrowse.Text = "浏览选择...";
            _btnBrowse.Location = new Point(490, 113);
            _btnBrowse.Size = new Size(104, 30);
            _btnBrowse.Click += OnBrowseClick;
            this.Controls.Add(_btnBrowse);

            _lblStatus = new Label();
            _lblStatus.AutoSize = true;
            _lblStatus.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            _lblStatus.Location = new Point(26, 155);
            this.Controls.Add(_lblStatus);

            _btnInstall = new Button();
            _btnInstall.Text = "一键安装汉化";
            _btnInstall.Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            _btnInstall.BackColor = Color.FromArgb(25, 135, 84);
            _btnInstall.ForeColor = Color.White;
            _btnInstall.FlatStyle = FlatStyle.Flat;
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Location = new Point(26, 198);
            _btnInstall.Size = new Size(270, 48);
            _btnInstall.Cursor = Cursors.Hand;
            _btnInstall.Click += OnInstallClick;
            this.Controls.Add(_btnInstall);

            _btnUninstall = new Button();
            _btnUninstall.Text = "一键卸载还原 (恢复原版)";
            _btnUninstall.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Regular);
            _btnUninstall.BackColor = Color.FromArgb(220, 53, 69);
            _btnUninstall.ForeColor = Color.White;
            _btnUninstall.FlatStyle = FlatStyle.Flat;
            _btnUninstall.FlatAppearance.BorderSize = 0;
            _btnUninstall.Location = new Point(324, 198);
            _btnUninstall.Size = new Size(270, 48);
            _btnUninstall.Cursor = Cursors.Hand;
            _btnUninstall.Click += OnUninstallClick;
            this.Controls.Add(_btnUninstall);

            string detected = AutoDetectGamePath();
            if (!string.IsNullOrEmpty(detected)) _txtPath.Text = detected;
            else RefreshStatus();
        }

        private static bool IsValidGameDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            return File.Exists(Path.Combine(dir, "QuestQuest.exe")) && Directory.Exists(Path.Combine(dir, "Games"));
        }

        private static string AutoDetectGamePath()
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            if (IsValidGameDir(appDir)) return Path.GetFullPath(appDir);
            DirectoryInfo parent = Directory.GetParent(appDir);
            if (parent != null && IsValidGameDir(parent.FullName)) return parent.FullName;

            List<string> steamRoots = new List<string>();
            try
            {
                object v1 = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null);
                if (v1 != null) steamRoots.Add(v1.ToString().Replace('/', '\\'));
                object v2 = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null);
                if (v2 != null) steamRoots.Add(v2.ToString().Replace('/', '\\'));
            }
            catch { }

            List<string> libraries = new List<string>();
            for (int i = 0; i < steamRoots.Count; i++)
            {
                string sr = steamRoots[i];
                if (!Directory.Exists(sr)) continue;
                libraries.Add(sr);
                string vdf = Path.Combine(sr, @"steamapps\libraryfolders.vdf");
                if (File.Exists(vdf))
                {
                    try
                    {
                        string content = File.ReadAllText(vdf, Encoding.UTF8);
                        MatchCollection mc = Regex.Matches(content, "\"path\"\\s+\"([^\"]+)\"");
                        foreach (Match m in mc)
                        {
                            string lp = m.Groups[1].Value.Replace("\\\\", "\\");
                            libraries.Add(lp);
                        }
                    }
                    catch { }
                }
            }

            foreach (DriveInfo di in DriveInfo.GetDrives())
            {
                if (!di.IsReady) continue;
                string r = di.RootDirectory.FullName;
                libraries.Add(Path.Combine(r, "steam"));
                libraries.Add(Path.Combine(r, "Steam"));
                libraries.Add(Path.Combine(r, "SteamLibrary"));
                libraries.Add(Path.Combine(r, @"Program Files (x86)\Steam"));
            }

            for (int i = 0; i < libraries.Count; i++)
            {
                string cand = Path.Combine(libraries[i], @"steamapps\common\Quest Quest");
                if (IsValidGameDir(cand)) return Path.GetFullPath(cand);
            }
            return "";
        }

        private void OnPathChanged(object sender, EventArgs e) { RefreshStatus(); }

        private void RefreshStatus()
        {
            string dir = _txtPath.Text.Trim();
            if (!IsValidGameDir(dir))
            {
                _lblStatus.Text = "⚠ 未识别到 QuestQuest.exe，请点击右侧“浏览选择...”定位游戏根目录。";
                _lblStatus.ForeColor = Color.FromArgb(214, 51, 132);
                _btnInstall.Enabled = false;
                _btnUninstall.Enabled = false;
                return;
            }
            _btnInstall.Enabled = true;
            _btnUninstall.Enabled = true;
            bool installed = File.Exists(Path.Combine(dir, @"BepInEx\plugins\QuestQuestChinesePatch.dll")) &&
                             File.Exists(Path.Combine(dir, @"Games\TrollBridge\BepInEx\plugins\QuestQuestChinesePatch.dll"));
            if (installed)
            {
                _lblStatus.Text = "✔ 已精准定位游戏目录（当前状态：已安装简体中文汉化补丁）";
                _lblStatus.ForeColor = Color.FromArgb(25, 135, 84);
            }
            else
            {
                _lblStatus.Text = "✔ 已精准定位游戏目录（当前状态：英文原版，可一键安装汉化）";
                _lblStatus.ForeColor = Color.FromArgb(13, 110, 253);
            }
        }

        private void OnBrowseClick(object sender, EventArgs e)
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = "请选择 Steam 游戏《Quest Quest》的安装根目录（包含 QuestQuest.exe 的文件夹）";
                if (fbd.ShowDialog() == DialogResult.OK) _txtPath.Text = fbd.SelectedPath;
            }
        }

        private static bool CheckGameRunning()
        {
            for (int i = 0; i < ExeNames.Length; i++)
            {
                Process[] ps = Process.GetProcessesByName(ExeNames[i]);
                if (ps != null && ps.Length > 0)
                {
                    MessageBox.Show("检测到游戏进程 [" + ExeNames[i] + ".exe] 正在运行中！\n请先关闭游戏窗口，然后再点击安装或卸载。",
                        "请先关闭游戏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return true;
                }
            }
            return false;
        }

        private static void CopyDirectoryRecursive(string srcDir, string dstDir)
        {
            Directory.CreateDirectory(dstDir);
            foreach (string file in Directory.GetFiles(srcDir))
            {
                string destFile = Path.Combine(dstDir, Path.GetFileName(file));
                File.Copy(file, destFile, true);
            }
            foreach (string sub in Directory.GetDirectories(srcDir))
            {
                string destSub = Path.Combine(dstDir, Path.GetFileName(sub));
                CopyDirectoryRecursive(sub, destSub);
            }
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            if (CheckGameRunning()) return;
            string gameDir = _txtPath.Text.Trim();
            string payloadDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PatchData");
            string commonDir = Path.Combine(payloadDir, "Common_Base");
            string modsDir = Path.Combine(payloadDir, "Modules");

            if (!Directory.Exists(commonDir) || !Directory.Exists(modsDir))
            {
                MessageBox.Show("未找到补丁数据目录 PatchData！\n请先将下载的 .zip 压缩包【完整解压】到文件夹后再运行本安装工具（不要直接在压缩包内双击运行）。",
                    "请先完整解压压缩包", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                this.Cursor = Cursors.WaitCursor;
                for (int i = 0; i < SubTargets.Length; i++)
                {
                    string targetRoot = string.IsNullOrEmpty(SubTargets[i]) ? gameDir : Path.Combine(gameDir, SubTargets[i]);
                    if (!Directory.Exists(targetRoot)) continue;

                    CopyDirectoryRecursive(commonDir, targetRoot);
                    string modSrc = Path.Combine(modsDir, ModNames[i]);
                    if (Directory.Exists(modSrc)) CopyDirectoryRecursive(modSrc, targetRoot);

                    string autoCache = Path.Combine(targetRoot, @"BepInEx\Translation\zh\Text\_AutoGeneratedTranslations.txt");
                    if (File.Exists(autoCache)) File.Delete(autoCache);
                }
                this.Cursor = Cursors.Default;
                RefreshStatus();
                MessageBox.Show("《Quest Quest》四合一简体中文汉化补丁已全部安装完成！\n\n现在可以直接从 Steam 启动游戏畅玩了！",
                    "安装成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                this.Cursor = Cursors.Default;
                MessageBox.Show("安装过程中发生错误：\n" + ex.Message, "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnUninstallClick(object sender, EventArgs e)
        {
            if (CheckGameRunning()) return;
            string gameDir = _txtPath.Text.Trim();
            DialogResult dr = MessageBox.Show("确定要卸载简体中文汉化补丁，将全部 4 个模块还原为英文原版吗？\n（不会影响您的游戏存档）",
                "确认卸载还原", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (dr != DialogResult.Yes) return;

            try
            {
                this.Cursor = Cursors.WaitCursor;
                for (int i = 0; i < SubTargets.Length; i++)
                {
                    string targetRoot = string.IsNullOrEmpty(SubTargets[i]) ? gameDir : Path.Combine(gameDir, SubTargets[i]);
                    if (!Directory.Exists(targetRoot)) continue;

                    string[] rootFiles = new string[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version" };
                    for (int f = 0; f < rootFiles.Length; f++)
                    {
                        string fp = Path.Combine(targetRoot, rootFiles[f]);
                        if (File.Exists(fp)) File.Delete(fp);
                    }
                    string bepDir = Path.Combine(targetRoot, "BepInEx");
                    if (Directory.Exists(bepDir)) Directory.Delete(bepDir, true);
                }
                this.Cursor = Cursors.Default;
                RefreshStatus();
                MessageBox.Show("已将全部 4 个模块无痕卸载并还原为英文原版！", "卸载完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                this.Cursor = Cursors.Default;
                MessageBox.Show("卸载过程中发生错误：\n" + ex.Message, "卸载失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
