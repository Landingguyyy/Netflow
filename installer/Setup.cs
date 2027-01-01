using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Netflow Setup")]
[assembly: AssemblyDescription("Netflow 安装程序")]
[assembly: AssemblyCompany("Netflow")]
[assembly: AssemblyProduct("Netflow")]
[assembly: AssemblyVersion("0.6.5.0")]
[assembly: AssemblyFileVersion("0.6.5.0")]

static class SetupProgram
{
    private const string RunValueName = "NetTrafficMeter";
    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Netflow";
    private const string AppVersion = "0.6.5";
    private const string EmbeddedExe = "Netflow.exe";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool DeleteFile(string path);

    private static string InstallDir
    {
        get
        {
            return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"), "Netflow");
        }
    }

    private static string InstalledExe { get { return Path.Combine(InstallDir, "Netflow.exe"); } }
    private static string UninstallerExe { get { return Path.Combine(InstallDir, "NetflowSetup.exe"); } }

    public static string InstallPathText { get { return InstallDir; } }

    public static void Install()
    {
        InstallCore();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        bool silent = false;
        bool uninstall = false;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "-silent", StringComparison.OrdinalIgnoreCase))
                silent = true;
            if (string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "/uninstall", StringComparison.OrdinalIgnoreCase))
                uninstall = true;
        }

        if (uninstall)
        {
            return RunUninstall(silent);
        }

        if (silent)
        {
            try
            {
                InstallCore();
                return 0;
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "NetflowSetup-error.log"), ex.ToString()); }
                catch { }
                return 1;
            }
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SetupForm());
        return 0;
    }

    private static void InstallCore()
    {
        Directory.CreateDirectory(InstallDir);
        StopRunningApp();

        byte[] payload;
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedExe))
        {
            if (stream == null) throw new InvalidOperationException("安装包内缺少应用程序数据。");
            using (MemoryStream memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                payload = memory.ToArray();
            }
        }

        string tempExe = InstalledExe + ".new";
        File.WriteAllBytes(tempExe, payload);
        if (File.Exists(InstalledExe))
        {
            File.Delete(InstalledExe);
        }
        File.Move(tempExe, InstalledExe);
        RemoveZoneMarker(InstalledExe);

        string runningSetup = Application.ExecutablePath;
        if (!string.Equals(Path.GetFullPath(runningSetup), Path.GetFullPath(UninstallerExe), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                File.Copy(runningSetup, UninstallerExe, true);
                RemoveZoneMarker(UninstallerExe);
            }
            catch
            {
                // The uninstaller copy is a convenience; installation must still succeed if it is locked.
            }
        }

        CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Netflow.lnk"));
        string startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Netflow");
        Directory.CreateDirectory(startMenuDir);
        CreateShortcut(Path.Combine(startMenuDir, "Netflow.lnk"));

        using (RegistryKey run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
        {
            run.SetValue(RunValueName, "\"" + InstalledExe + "\" --autostart", RegistryValueKind.String);
        }

        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath))
        {
            key.SetValue("DisplayName", "Netflow", RegistryValueKind.String);
            key.SetValue("DisplayVersion", AppVersion, RegistryValueKind.String);
            key.SetValue("Publisher", "Netflow", RegistryValueKind.String);
            key.SetValue("InstallLocation", InstallDir, RegistryValueKind.String);
            key.SetValue("DisplayIcon", InstalledExe + ",0", RegistryValueKind.String);
            key.SetValue("UninstallString", "\"" + UninstallerExe + "\" --uninstall", RegistryValueKind.String);
            key.SetValue("QuietUninstallString", "\"" + UninstallerExe + "\" --uninstall --silent", RegistryValueKind.String);
            key.SetValue("EstimatedSize", 512, RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"), RegistryValueKind.String);
        }

        StartInstalledApp();
    }

    private static void StopRunningApp()
    {
        foreach (string name in new string[] { "Netflow", "NetTrafficMeter" })
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(name); }
            catch { continue; }
            foreach (Process process in processes)
            {
                try
                {
                    process.Kill();
                    process.WaitForExit(3000);
                }
                catch { }
                finally { process.Dispose(); }
            }
        }
        Thread.Sleep(250);
    }

    private static void CreateShortcut(string lnkPath)
    {
        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) throw new InvalidOperationException("无法调用 Windows 快捷方式组件。");
        object shell = Activator.CreateInstance(shellType);
        object shortcut = null;
        try
        {
            shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { InstalledExe });
            shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { InstallDir });
            shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { InstalledExe + ",0" });
            shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "Netflow 网络流量监测" });
            shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void StartInstalledApp()
    {
        ProcessStartInfo info = new ProcessStartInfo(InstalledExe);
        info.WorkingDirectory = InstallDir;
        info.UseShellExecute = false;
        Process.Start(info);
        Thread.Sleep(600);
    }

    private static void RemoveZoneMarker(string path)
    {
        try { DeleteFile(path + ":Zone.Identifier"); }
        catch { }
    }

    private static int RunUninstall(bool silent)
    {
        if (!silent)
        {
            DialogResult result = MessageBox.Show(
                "确定要卸载 Netflow 吗？\r\n\r\n已保存的网络流量统计会保留在本机，不会自动删除。",
                "卸载 Netflow",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question);
            if (result != DialogResult.OK) return 0;
        }
        try
        {
            UninstallCore();
            if (!silent)
            {
                MessageBox.Show("Netflow 已卸载。已保存的流量统计仍保留在本机。", "卸载完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return 0;
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show("卸载失败：" + ex.Message, "Netflow", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void UninstallCore()
    {
        StopRunningApp();
        try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Netflow.lnk")); } catch { }
        string startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Netflow");
        try { Directory.Delete(startMenuDir, true); } catch { }
        try
        {
            using (RegistryKey run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (run != null) run.DeleteValue(RunValueName, false);
            }
        }
        catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, false); } catch { }

        string runningPath = Path.GetFullPath(Application.ExecutablePath);
        string dir = Path.GetFullPath(InstallDir);
        bool runningInsideInstallDir = runningPath.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        if (!runningInsideInstallDir)
        {
            try { Directory.Delete(dir, true); } catch { }
        }
        else
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo("cmd.exe");
                info.Arguments = "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"" + dir + "\"";
                info.CreateNoWindow = true;
                info.UseShellExecute = false;
                info.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(info);
            }
            catch { }
        }
    }
}

sealed class SetupForm : Form
{
    private readonly Label _status;
    private readonly Button _primary;
    private readonly Button _cancel;
    private bool _installed;

    public SetupForm()
    {
        Text = "Netflow 安装程序";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        Font = new Font("Microsoft YaHei UI", 9.5f);
        BackColor = Color.FromArgb(9, 13, 19);
        ForeColor = Color.FromArgb(234, 241, 251);
        ClientSize = new Size(540, 300);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;

        Label title = new Label();
        title.Text = "Netflow";
        title.Font = new Font("Microsoft YaHei UI", 22f, FontStyle.Bold);
        title.ForeColor = Color.FromArgb(200, 255, 61);
        title.AutoSize = true;
        title.Location = new Point(28, 22);
        Controls.Add(title);

        Label subtitle = new Label();
        subtitle.Text = "本地网络流量监测 · 安装程序 v" + SetupProgramVersion;
        subtitle.ForeColor = Color.FromArgb(156, 169, 188);
        subtitle.AutoSize = true;
        subtitle.Location = new Point(32, 78);
        Controls.Add(subtitle);

        Label description = new Label();
        description.Text = "将安装到当前用户目录，无需管理员权限：\r\n" + SetupProgram.InstallPathText + "\r\n\r\n安装完成后会创建桌面与开始菜单快捷方式，注册开机自启，\r\n并立即在后台开始计量。你的历史统计数据不会受影响。";
        description.ForeColor = Color.FromArgb(214, 224, 238);
        description.Location = new Point(32, 112);
        description.Size = new Size(480, 106);
        Controls.Add(description);

        _status = new Label();
        _status.Text = "";
        _status.ForeColor = Color.FromArgb(156, 169, 188);
        _status.Location = new Point(32, 215);
        _status.Size = new Size(475, 24);
        Controls.Add(_status);

        _primary = new Button();
        _primary.Text = "安装";
        _primary.FlatStyle = FlatStyle.Flat;
        _primary.BackColor = Color.FromArgb(200, 255, 61);
        _primary.ForeColor = Color.FromArgb(8, 12, 18);
        _primary.FlatAppearance.BorderSize = 0;
        _primary.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        _primary.Location = new Point(306, 246);
        _primary.Size = new Size(104, 36);
        _primary.Click += OnPrimaryClick;
        Controls.Add(_primary);

        _cancel = new Button();
        _cancel.Text = "取消";
        _cancel.FlatStyle = FlatStyle.Flat;
        _cancel.BackColor = Color.FromArgb(22, 29, 40);
        _cancel.ForeColor = Color.FromArgb(214, 224, 238);
        _cancel.FlatAppearance.BorderColor = Color.FromArgb(52, 65, 84);
        _cancel.Font = new Font("Microsoft YaHei UI", 10f);
        _cancel.Location = new Point(420, 246);
        _cancel.Size = new Size(90, 36);
        _cancel.Click += delegate { Close(); };
        Controls.Add(_cancel);

        AcceptButton = _primary;
        CancelButton = _cancel;
    }

    private const string SetupProgramVersion = "0.6.5";

    private void OnPrimaryClick(object sender, EventArgs e)
    {
        if (_installed)
        {
            Close();
            return;
        }
        _status.Text = "正在安装并启动 Netflow…";
        _status.ForeColor = Color.FromArgb(200, 255, 61);
        _primary.Enabled = false;
        _cancel.Enabled = false;
        Application.DoEvents();
        try
        {
            SetupProgram.Install();
            _installed = true;
            _status.Text = "安装完成，Netflow 已在后台启动，可从桌面或托盘打开。";
            _status.ForeColor = Color.FromArgb(120, 230, 170);
            _primary.Text = "完成";
            _primary.Enabled = true;
            _cancel.Visible = false;
        }
        catch (Exception ex)
        {
            _primary.Enabled = true;
            _cancel.Enabled = true;
            _status.Text = "安装失败：" + ex.Message;
            _status.ForeColor = Color.FromArgb(255, 110, 110);
        }
    }
}
