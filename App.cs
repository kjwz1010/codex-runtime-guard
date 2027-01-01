using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography.X509Certificates;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using static System.Environment;
[assembly: AssemblyVersion("2.0.3.0")]
[assembly: AssemblyProduct("Codex Runtime Guard")]
[assembly: AssemblyTitle("Codex Runtime Guard")]
[assembly: AssemblyDescription("Codex Runtime Guard")]
class Settings {
    public bool AutoStart, StartHidden, Enabled;
    public bool CloseToTray = true, Notify = true;
    public int Interval = 1, Retention = 1, Theme;
    public string Thumbprint;
}

class Manager {
    const string Title = "Codex Runtime Guard";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "Codex Runtime Guard";
    const string PreviousRunName = "CodexRuntimeFilter2";
    const string CertificateKey = @"Software\CodexRuntimeGuard";
    const string CertificateValue = "TrustedThumbprint";
    static readonly string Home = GetFolderPath(SpecialFolder.UserProfile);
    static readonly string LocalData = GetFolderPath(SpecialFolder.LocalApplicationData);
    static string Data = Path.Combine(LocalData, "CodexRuntimeGuard");
    static string Logs => Path.Combine(Data,"logs");
    static string Config => Path.Combine(Data,"config.json");
    static string Certs => Path.Combine(Data,"certs");
    static readonly string Exe = Assembly.GetExecutingAssembly().Location;
    static readonly string Root = Path.GetDirectoryName(Exe);
    static readonly string Identity = WindowsIdentity.GetCurrent().User.Value;
    static readonly string Instance = @"Local\CodexRuntimeGuard-" + Identity;
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static Settings settings;
    static EventWaitHandle show, quit;
    Window window;
    Forms.NotifyIcon tray;
    Forms.ToolStripMenuItem toggle, login, alerts;
    DispatcherTimer timer;
    Process proxy;
    bool busy, ready, exiting;
    string version, failure, lastTheme, logStamp;
    readonly Dictionary<string,DateTime> notices = new Dictionary<string,DateTime>();
    static readonly object logLock = new object();

    static void PrivateDirectory(string path) {
        var dir = Directory.CreateDirectory(path);
        if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("数据目录不能是链接 " + path);
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        foreach (var sid in new[]{Identity,"S-1-5-18"}) {
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid),
                FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        }
        dir.SetAccessControl(acl);
    }
    static void Save() {
        File.WriteAllText(Config+".tmp",Json.Serialize(settings));
        if (File.Exists(Config)) File.Replace(Config+".tmp",Config,null);
        else File.Move(Config+".tmp",Config);
    }
    static void SetLogin(bool value) {
        string command = "\"" + Exe + "\" --login";
        if (!value && !string.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+RunKey,RunName,null) as string,command,StringComparison.OrdinalIgnoreCase)) {
            settings.AutoStart=false;
            return;
        }
        using (var key = Registry.CurrentUser.CreateSubKey(RunKey)) {
            if (value) key.SetValue(RunName,command);
            else if (string.Equals(key.GetValue(RunName) as string,command,StringComparison.OrdinalIgnoreCase))
                key.DeleteValue(RunName,false);
        }
        settings.AutoStart=value;
    }
    static void UpgradeLogin() {
        string oldCommand = "\"" + Path.Combine(Root, "CodexRuntimeFilter.exe") + "\" --login";
        string registered = Registry.GetValue(@"HKEY_CURRENT_USER\" + RunKey, PreviousRunName, null) as string;
        if (!string.Equals(registered, oldCommand, StringComparison.OrdinalIgnoreCase)) return;

        SetLogin(settings.AutoStart);
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true)) {
            if (string.Equals(key.GetValue(PreviousRunName) as string, oldCommand, StringComparison.OrdinalIgnoreCase))
                key.DeleteValue(PreviousRunName, false);
        }
    }
    static bool Trust(string thumb, bool remove=false) {
        if (string.IsNullOrEmpty(thumb)) return false;
        using (var store = new X509Store(StoreName.Root,StoreLocation.CurrentUser)) {
            store.Open(remove ? OpenFlags.ReadWrite : OpenFlags.ReadOnly);
            var found=store.Certificates.Find(X509FindType.FindByThumbprint,thumb,false);
            if (remove && found.Count>0) {
                foreach (var cert in found) {
                    if (cert.GetNameInfo(X509NameType.SimpleName, false) != "mitmproxy" || cert.Subject != cert.Issuer)
                        throw new Exception("证书名称或颁发者不匹配，已停止撤销。");
                    store.Remove(cert);
                }
                if (Trust(thumb)) throw new Exception("证书仍受信任，请核对指纹 " + thumb);
            }
            return found.Count>0;
        }
    }
    static string SavedThumbprint() {
        using (var key = Registry.CurrentUser.OpenSubKey(CertificateKey))
            return key?.GetValue(CertificateValue) as string;
    }
    static void RememberCertificate(string thumbprint) {
        string previous = SavedThumbprint();
        if (string.Equals(previous, thumbprint, StringComparison.OrdinalIgnoreCase)) return;
        if (Trust(previous)) throw new InvalidOperationException("之前的根证书仍受信任，请先核对指纹 " + previous);
        using (var key = Registry.CurrentUser.CreateSubKey(CertificateKey))
            key.SetValue(CertificateValue, thumbprint);
    }
    static void RevokeForUninstall() {
        // A lost profile must not leave a trusted CA behind. Never select a root by name alone.
        var thumbprints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool needsFingerprint = false;
        foreach (string value in new[] { SavedThumbprint(), settings.Thumbprint }) {
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (value.Length == 40 && value.All(Uri.IsHexDigit)) thumbprints.Add(value);
            else needsFingerprint = true;
        }
        if (Directory.Exists(Certs)) {
            PrivateDirectory(Certs);
            foreach (string file in new[] { "mitmproxy-ca-cert.cer", "mitmproxy-ca-cert.pem" }) {
                string path = Path.Combine(Certs, file);
                if (!File.Exists(path)) continue;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("证书文件不能是链接 " + path);
                try {
                    using (var cert = new X509Certificate2(path))
                        thumbprints.Add(cert.Thumbprint);
                } catch (System.Security.Cryptography.CryptographicException) {
                    needsFingerprint = true;
                }
            }
            if (File.Exists(Path.Combine(Certs, "mitmproxy-ca.pem"))) needsFingerprint = true;
        }
        if (thumbprints.Count > 1 || (thumbprints.Count == 0 && needsFingerprint))
            throw new InvalidOperationException("无法唯一确认本程序根证书的指纹，请保留证书目录并核对 " + Certs);
        Trust(thumbprints.SingleOrDefault(), true);
        ForgetCertificate();
    }
    static void ForgetCertificate() {
        bool empty;
        using (var key = Registry.CurrentUser.OpenSubKey(CertificateKey, true)) {
            if (key == null) return;
            key.DeleteValue(CertificateValue, false);
            empty = key.ValueCount == 0 && key.SubKeyCount == 0;
        }
        if (empty) Registry.CurrentUser.DeleteSubKey(CertificateKey, false);
    }
    static void CleanData() {
        RevokeForUninstall();
        SetLogin(false);
        if (!Directory.Exists(Data)) return;
        foreach (var folder in new[]{Logs,Certs}) {
            if (!Directory.Exists(folder)) continue;
            PrivateDirectory(folder);
            foreach (string file in Directory.GetFiles(folder)) {
                string name=Path.GetFileName(file);
                if (folder==Logs ? IsLog(file) : name.StartsWith("mitmproxy-"))
                    File.Delete(file);
            }
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        File.Delete(Config);
        File.Delete(Config+".tmp");
        if (!Directory.EnumerateFileSystemEntries(Data).Any()) Directory.Delete(Data);
    }
    [STAThread]
    static int Main(string[] args) {
        string action=args.FirstOrDefault() ?? "--show";
        if (action == "--prepare-upgrade" && args.Length >= 2) {
            try {
                if (!UninstallSupport.WaitForEngine(args[1])) return UninstallSupport.RetryAfterRestart;
                return args.Contains("--replace-driver")
                    ? UninstallSupport.CheckDriver(args[1], args.Contains("--silent"))
                    : 0;
            } catch (Exception) { return 1; }
        }
        bool stop=action=="--shutdown" || action=="--uninstall";
        try {
            using (var mutex=new Mutex(false,Instance)) {
                bool owner;
                try {owner=mutex.WaitOne(0);} catch(AbandonedMutexException) {owner=true;}
                if (!owner) {
                    using(var signal=EventWaitHandle.OpenExisting(Instance+(stop?"-quit":"-show"))) signal.Set();
                    if (!stop) return 0;
                    try {if (!mutex.WaitOne(20000)) return 2;} catch(AbandonedMutexException) {}
                }
                try {
                    if (action=="--shutdown") return 0;
                    // Reuse the previous profile so upgrades keep the same local CA and logs.
                    string previousData = Path.Combine(LocalData, "CodexRuntimeFilter");
                    if (!File.Exists(Config) && !Directory.Exists(Certs) &&
                        (File.Exists(Path.Combine(previousData, "config.json")) || Directory.Exists(Path.Combine(previousData, "certs"))))
                        Data = previousData;
                    if (Directory.Exists(Path.Combine(Root,"UserData")) && !File.Exists(Config) && !Directory.Exists(Certs))
                        Data=Path.Combine(Root,"UserData");
                    if (action == "--uninstall") {
                        settings = new Settings();
                        if (!UninstallSupport.WaitForEngine(Root)) {
                            SetLogin(false);
                            return UninstallSupport.RetryAfterRestart;
                        }
                        if (Directory.Exists(Data)) PrivateDirectory(Data);
                        if (File.Exists(Config)) {
                            string contents = File.ReadAllText(Config);
                            try {
                                settings = Json.Deserialize<Settings>(contents) ?? new Settings();
                            } catch (Exception error) when (error is ArgumentException || error is InvalidOperationException ||
                                error is FormatException || error is InvalidCastException || error is OverflowException) {
                                // A damaged configuration can still be recovered from the CA or the independent fingerprint.
                            }
                        }
                        CleanData();
                        int status = UninstallSupport.CheckDriver(Root, args.Contains("--silent"));
                        if (status == 0 && args.Length > 1 && int.TryParse(args[1], out int uninstallPid))
                            UninstallSupport.ScheduleTempCleanup(Root, uninstallPid);
                        return status;
                    }
                    if (!Directory.Exists(Data)) {
                        try { Directory.CreateDirectory(Data); }
                        catch(UnauthorizedAccessException) { Data=Path.Combine(Root,"UserData"); }
                    }
                    PrivateDirectory(Data);
                    settings=File.Exists(Config)?Json.Deserialize<Settings>(File.ReadAllText(Config)):new Settings();
                    if (action == "--configure-upgrade") {
                        UpgradeLogin();
                        return 0;
                    }
                    PrivateDirectory(Logs);
                    if(action=="--configure") {
                        SetLogin(args[1]=="1");
                        settings.StartHidden=args[2]=="1";
                        Save();
                        return 0;
                    }
                    show=new EventWaitHandle(false,EventResetMode.AutoReset,Instance+"-show");
                    quit=new EventWaitHandle(false,EventResetMode.AutoReset,Instance+"-quit");
                    new Manager().Run(action=="--login");
                    return 0;
                } finally {mutex.ReleaseMutex();}
            }
        } catch(Exception ex) {
            if (action == "--uninstall" && !args.Contains("--silent")) MessageBox.Show(ex.GetBaseException().Message, Title);
            if (!stop && action!="--configure" && action!="--configure-upgrade") MessageBox.Show(ex.GetBaseException().Message,Title);
            return 1;
        }
    }
    static bool IsLog(string file) => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file),
        @"^(events|manager|error)-\d{4}-\d{2}-\d{2}\.log$");
    static void Log(string message,string prefix="manager") {
        lock(logLock) {
            try { File.AppendAllText(Path.Combine(Logs,prefix+DateTime.Now.ToString("-yyyy-MM-dd")+".log"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ")+message+NewLine); } catch(IOException) {}
        }
    }
    static Process Engine(string action) {
        var info=new ProcessStartInfo(Path.Combine(Root,@"runtime\python.exe"),@"-B -u engine\launcher.py "+action) {
            WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
            RedirectStandardError=true,StandardOutputEncoding=System.Text.Encoding.UTF8,
            StandardErrorEncoding=System.Text.Encoding.UTF8
        };
        info.EnvironmentVariables["CRF_DATA"]=Data;
        var process=new Process {StartInfo=info};
        process.ErrorDataReceived+=(s,e)=>{if(e.Data!=null) Log(e.Data,"error");};
        process.Start();
        process.BeginErrorReadLine();
        return process;
    }
    static string Inspect(string action) {
        using(var process=Engine(action)) {
            var output=process.StandardOutput.ReadToEndAsync();
            if(!process.WaitForExit(30000)) {process.Kill();throw new Exception("检查超时，请重试。");}
            process.WaitForExit();
            if(process.ExitCode!=0) throw new Exception("运行环境检查失败，请查看日志目录中的 error 文件。");
            return output.Result.Trim().Split('\n').Last().Trim();
        }
    }
    static bool Confirm(string text) => MessageBox.Show(text,Title,MessageBoxButton.YesNo,
        MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    static bool HandleLegacy() {
        string old=Path.Combine(Home,"CodexRuntimeFilter");
        string id=Path.Combine(old,"thumbprint.txt");
        if(!File.Exists(id)) return true;
        string thumb=File.ReadAllText(id).Trim();
        if(!Trust(thumb)) return true;
        var cert=new X509Certificate2(Path.Combine(old,@"certs\mitmproxy-ca-cert.cer"));
        if(cert.Thumbprint!=thumb) throw new Exception("旧版证书不匹配，请先手动停用旧版。");
        if(!Confirm("检测到旧版证书仍受信任。是否停止旧版代理并撤销旧版证书信任？\n\n将保留旧版文件和日志。原版登录脚本在证书撤销后会保持停用。")) return false;
        foreach(var relative in new[]{@"venv\Scripts\mitmdump.exe",@"runtime\python.exe"}) {
            string path=Path.Combine(old,relative);
            foreach(var item in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path))) {
                using(item) {
                    string actual;
                    try {actual=item.MainModule.FileName;} catch {continue;}
                    if(!path.Equals(actual,StringComparison.OrdinalIgnoreCase)) continue;
                    using(var kill=Process.Start(new ProcessStartInfo(Path.Combine(SystemDirectory,"taskkill.exe"),
                        "/PID "+item.Id+" /T /F"){UseShellExecute=false,CreateNoWindow=true})) {
                        if(!kill.WaitForExit(8000)||!item.WaitForExit(3000)) throw new Exception("请先手动停止旧版代理。");
                    }
                }
            }
        }
        Trust(thumb,true);
        return true;
    }

    T Control<T>(string name) where T:class => (T)window.FindName(name);
    void Label(string name,string text) => Control<TextBlock>(name).Text=text;
    void Reveal() {
        window.Show();
        if(window.WindowState==WindowState.Minimized) window.WindowState=WindowState.Normal;
        window.Activate();
    }
    void Report(string error) {
        failure=error;
        Log(error.Replace(NewLine," "));
        Reveal();
        MessageBox.Show(window,error,Title,MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    void Stop() {
        ready=false;
        if(proxy!=null) {
            if(!proxy.HasExited) {
                proxy.Kill();
                if(!proxy.WaitForExit(5000)) throw new Exception("代理未能退出，请重试。");
            }
            proxy.Dispose();
            proxy=null;
            Log("代理已停止");
        }
        Trust(settings.Thumbprint,true);
        if (settings.Thumbprint != null &&
            string.Equals(settings.Thumbprint, SavedThumbprint(), StringComparison.OrdinalIgnoreCase))
            ForgetCertificate();
    }
    async void Toggle(bool resume=false) {
        if(busy) return;
        busy=true;
        failure=null;
        try {
            if(proxy!=null || (!resume && Trust(settings.Thumbprint))) {
                settings.Enabled=false;
                Save();
                Stop();
                return;
            }
            Refresh();
            if(!HandleLegacy()) return;
            PrivateDirectory(Certs);
            version=await Task.Run(()=>Inspect("prepare"));
            if(exiting) return;
            var cert=new X509Certificate2(Path.Combine(Certs,"mitmproxy-ca-cert.cer"));
            if(!File.Exists(Path.Combine(Certs,"mitmproxy-ca.pem")) || cert.NotAfter<=DateTime.Now)
                throw new Exception("本地证书缺失或过期。");
            if(!resume || settings.Thumbprint!=cert.Thumbprint) {
                Reveal();
                if(!Confirm("是否启用降级拦截？\n\n程序将使用本地代理检查 ChatGPT.exe 对 persistent.oaistatic.com 的运行时下载。需要当前用户信任本机根证书，其信任范围不限于此域名。请勿分享私钥。\n\n证书指纹\n"+cert.Thumbprint+
                    "\n\n启用后，登录自启会恢复保护。停止拦截或退出程序时会撤销信任。Windows 可能要求确认根证书或驱动加载。")) return;
            }
            settings.Thumbprint=cert.Thumbprint;
            Save();
            RememberCertificate(cert.Thumbprint);
            if(!Trust(cert.Thumbprint)) {
                using(var store=new X509Store(StoreName.Root,StoreLocation.CurrentUser)) {
                    store.Open(OpenFlags.ReadWrite);
                    store.Add(cert);
                }
                if(!Trust(cert.Thumbprint)) throw new Exception("未授予证书信任。");
            }
            if(exiting) { Stop();return; }
            var current=proxy=Engine("start");
            var started=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            current.OutputDataReceived+=(s,e)=>{
                if(e.Data=="CRF_READY") started.TrySetResult(true);
                else if(e.Data==null) started.TrySetResult(false);
                else Log(e.Data,"error");
            };
            current.BeginOutputReadLine();
            await Task.WhenAny(started.Task,Task.Delay(45000));
            if(exiting) return;
            if(!started.Task.IsCompleted || !started.Task.Result || current.HasExited)
                throw new Exception("代理未能就绪。请检查驱动授权及 error 日志。");
            settings.Enabled=true;
            Save();
            ready=true;
            Log("代理已就绪，等待运行时下载请求");
        } catch(Exception ex) {
            settings.Enabled=false;
            try {Stop(); Save();} catch(Exception cleanup) {Report(cleanup.Message);}
            Report(ex.Message);
        } finally {
            busy=false;
            if(!exiting) Refresh();
        }
    }
    void ExitApp(bool keepEnabled) {
        if(exiting) return;
        exiting=true;
        try {
            Stop();
            if(!keepEnabled) settings.Enabled=false;
            Save();
        } catch(Exception ex) {exiting=false;Report(ex.Message);return;}
        timer.Stop();
        tray.Dispose();
        Application.Current.Shutdown();
    }
    void Theme() {
        bool dark=settings.Theme==2 || (settings.Theme==0 &&
            (int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)==0);
        string colors=dark?"101722 182230 F3F7FC A5B5CB 304054 76B6FF 203850 233447":
            "F4F7FB FFFFFF 17283D 56687E DFE6EF 155DCE E8F1FF EFF4FA";
        if(lastTheme==colors) return;
        lastTheme=colors;
        string[] keys="Bg Card Ink Muted Line Accent Tint Hover".Split(' ');
        int index=0;
        foreach(string color in colors.Split(' '))
            window.Resources[keys[index++]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+color));
    }
    void CleanupLogs(bool all) {
        DateTime cutoff=DateTime.Today.AddDays(1-new[]{7,30,90}[settings.Retention]);
        foreach(string file in Directory.GetFiles(Logs).Where(IsLog)) {
            if(all || File.GetLastWriteTime(file)<cutoff) File.Delete(file);
        }
        logStamp=null;
    }
    void History() {
        var files=new DirectoryInfo(Logs).GetFiles("*.log").Where(f=>IsLog(f.Name)&&!f.Name.StartsWith("error")).ToList();
        string stamp=DateTime.Today.Ticks+"-"+string.Join(",",files.Select(f=>f.Name+f.Length+":"+f.LastWriteTimeUtc.Ticks));
        if(stamp==logStamp) return;
        var rows=new List<string>();
        foreach(var file in files) {
            using(var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
            using(var reader=new StreamReader(stream)) {
                string line;
                while((line=reader.ReadLine())!=null) if(line.Length>20) rows.Add(line);
            }
        }
        rows.Reverse();
        rows=rows.OrderByDescending(line=>line.Substring(0,19)).ToList();
        var blocked=rows.Where(line=>line.Substring(20).StartsWith("BLOCK ")).ToList();
        Label("TodayCount",blocked.Count(line=>line.StartsWith(DateTime.Today.ToString("yyyy-MM-dd")))+" 次");
        Label("TotalCount",blocked.Count+" 次");
        var capture=rows.FirstOrDefault(line=>line.Substring(20).StartsWith("BLOCK ")||line.Substring(20).StartsWith("ALLOW "));
        Label("LastCapture",capture==null?"暂无记录":capture.Substring(0,19));
        var rendered=rows.Select(line=>line.Substring(0,19)+"    "+line.Substring(20)
            .Replace("BLOCK ","已拦截    ").Replace("ALLOW ","已放行    ").Replace("installed=None","本地版本未知")
            .Replace("installed=","本地 ").Replace("requested=","  请求 ").Replace("unrecognized package path","未识别的安装包路径")).ToList();
        if(rendered.Count==0) rendered.Add("暂无活动记录");
        Control<ListBox>("RecentList").ItemsSource=rendered.Take(3);
        Control<ListBox>("LogList").ItemsSource=rendered;
        if(logStamp!=null && settings.Notify && ready && blocked.Count>0) {
            string newest=blocked[0];
            string target=newest.Split('=').Last();
            DateTime time,previous;
            if(DateTime.TryParse(newest.Substring(0,19),out time) && (DateTime.Now-time).TotalSeconds<6 &&
                (!notices.TryGetValue(target,out previous)||(time-previous).TotalMinutes>=new[]{1,5,10,30}[settings.Interval])) {
                notices[target]=time;
                tray.ShowBalloonTip(4000,Title,"已拦截降级至 "+target,Forms.ToolTipIcon.Info);
            }
        }
        logStamp=stamp;
    }
    void Refresh() {
        bool trusted=Trust(settings.Thumbprint);
        if(!busy && ready && (proxy.HasExited || !trusted)) {
            Stop();
            trusted=false;
            failure="代理意外退出或证书信任已取消，请检查日志后重新启用。";
            Log(failure);
            tray.ShowBalloonTip(5000,Title,failure,Forms.ToolTipIcon.Warning);
        }
        bool unknown=version=="unknown";
        string state=busy?"正在处理":failure!=null?"保护异常":ready?unknown?"正在放行":"拦截已启用":trusted?"需要撤销证书":"拦截未启用";
        string action=ready||trusted?"停止拦截":"启用拦截";
        Label("StatusTitle",state);
        Label("StatusDetail",busy?"请留意 Windows 授权提示。":failure??(trusted&&!ready?"检测到残留信任，请先停止拦截。":
            unknown?"本地运行时未通过检查，下载请求将放行。":ready?"仅拦截低于本地版本的运行时下载。":"启用后将检查 ChatGPT 的运行时下载。"));
        Control<System.Windows.Shapes.Ellipse>("StatusDot").Fill=failure!=null?Brushes.IndianRed:
            busy||unknown||trusted&&!ready?Brushes.DarkOrange:ready?Brushes.MediumSeaGreen:Brushes.SlateGray;
        Label("ProxyStatus",ready?"已就绪":busy?"检查中":"未运行");
        Label("CertStatus",trusted?"已信任":"未信任");
        Label("RuntimeStatus",version==null?"检查中":unknown?"未识别":"检查通过");
        Label("CurrentVersion",version==null?"…":unknown?"未知":version);
        var chat=Process.GetProcessesByName("ChatGPT");
        Label("ChatStatus",chat.Length>0?"运行中":"未运行");
        foreach(var process in chat) process.Dispose();
        Control<Button>("ToggleButton").Content=toggle.Text=action;
        Control<Button>("ToggleButton").IsEnabled=toggle.Enabled=!busy;
        Control<Button>("CheckEnvironment").IsEnabled=!busy;
        login.Checked=settings.AutoStart;
        alerts.Checked=settings.Notify;
        tray.Text=Title+" · "+state;
        Theme();
        try {History();} catch(IOException) {}
    }

    void Bind(string name,bool initial,Action<bool> update) {
        var box=Control<CheckBox>(name);
        box.IsChecked=initial;
        RoutedEventHandler changed=(s,e)=>{update(box.IsChecked==true);Save();Refresh();};
        box.Checked+=changed;
        box.Unchecked+=changed;
    }
    void Bind(string name,int initial,Action<int> update) {
        var box=Control<ComboBox>(name);
        box.SelectedIndex=initial;
        box.SelectionChanged+=(s,e)=>{update(box.SelectedIndex);Save();Refresh();};
    }
    void Menu(string title,Action action) {
        tray.ContextMenuStrip.Items.Add(title,null,(s,e)=>action());
    }
    void LogsPage() {
        Control<TabControl>("Tabs").SelectedIndex=1;
        Reveal();
    }
    async void Check(bool manual) {
        if(busy || exiting) return;
        busy=true;
        try {
            Refresh();
            version=await Task.Run(()=>Inspect("check"));
            if(manual) {
                failure=null;
                MessageBox.Show(window,"离线依赖检查通过。\n"+(version=="unknown"?"未识别到完整运行时，下载将放行。":"本地运行时 "+version)+
                    "\n实际捕获情况请查看活动日志。",Title);
            }
        } catch(Exception ex) {version="unknown";Report(ex.Message);}
        finally {busy=false;if(!exiting) Refresh();}
    }
    void Run(bool auto) {
        var application=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
            window=(Window)System.Windows.Markup.XamlReader.Load(stream);
        window.Height=Math.Min(window.Height,SystemParameters.WorkArea.Height);
        application.MainWindow=window;
        application.DispatcherUnhandledException+=(s,e)=>{
            e.Handled=true;
            Report(e.Exception.GetBaseException().Message);
        };
        tray=new Forms.NotifyIcon {Icon=System.Drawing.Icon.ExtractAssociatedIcon(Exe),Text=Title,
            ContextMenuStrip=new Forms.ContextMenuStrip(),Visible=true};
        tray.DoubleClick+=(s,e)=>Reveal();
        Menu("打开主界面",Reveal);
        toggle=new Forms.ToolStripMenuItem("启用拦截",null,(s,e)=>Toggle());
        tray.ContextMenuStrip.Items.Add(toggle);
        Menu("查看活动日志",LogsPage);
        tray.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        login=new Forms.ToolStripMenuItem("开机自动启动",null,(s,e)=>Control<CheckBox>("AutoStart").IsChecked=!settings.AutoStart);
        alerts=new Forms.ToolStripMenuItem("拦截通知",null,(s,e)=>Control<CheckBox>("Notify").IsChecked=!settings.Notify);
        tray.ContextMenuStrip.Items.Add(login);
        tray.ContextMenuStrip.Items.Add(alerts);
        tray.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        Menu("退出并撤销证书",()=>ExitApp(false));
        Bind("AutoStart",settings.AutoStart,SetLogin);
        Bind("StartHidden",settings.StartHidden,value=>settings.StartHidden=value);
        Bind("CloseToTray",settings.CloseToTray,value=>settings.CloseToTray=value);
        Bind("Notify",settings.Notify,value=>settings.Notify=value);
        Bind("Interval",settings.Interval,value=>settings.Interval=value);
        Bind("Retention",settings.Retention,value=>{settings.Retention=value; CleanupLogs(false);});
        Bind("Theme",settings.Theme,value=>settings.Theme=value);
        Control<Button>("ViewAll").Click+=(s,e)=>LogsPage();
        Control<Button>("ToggleButton").Click+=(s,e)=>Toggle();
        Control<Button>("CheckEnvironment").Click+=(s,e)=>Check(true);
        Control<Button>("OpenLogs").Click+=(s,e)=>Process.Start("explorer.exe","\""+Logs+"\"");
        Control<Button>("ClearLogs").Click+=(s,e)=>{
            if(Confirm("清除所有活动记录和错误日志？拦截统计也会清零。")) {CleanupLogs(true); Refresh();}
        };
        Control<Button>("ShowCert").Click+=(s,e)=>{
            string path=Path.Combine(Certs,"mitmproxy-ca-cert.cer");
            if(!File.Exists(path)) {MessageBox.Show(window,"尚未生成本机证书。",Title);return;}
            var cert=new X509Certificate2(path);
            MessageBox.Show(window,cert.Subject+"\n有效期至 "+cert.NotAfter+"\n指纹 "+cert.Thumbprint+
                "\n"+(Trust(cert.Thumbprint)?"当前用户已信任":"未信任"),Title);
        };
        window.Closing+=(s,e)=>{
            if(exiting) return;
            e.Cancel=true;
            if(settings.CloseToTray) window.Hide();
            else window.Dispatcher.BeginInvoke(new Action(()=>ExitApp(false)));
        };
        application.SessionEnding+=(s,e)=>{try {Stop();} catch(Exception ex){Log(ex.Message);}};
        CleanupLogs(false);
        DateTime day=DateTime.Today;
        string manifest=Path.Combine(Home,@".cache\codex-runtimes\codex-primary-runtime\runtime.json");
        DateTime changed=File.GetLastWriteTimeUtc(manifest);
        timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
        timer.Tick+=(s,e)=>{
            if(quit.WaitOne(0)) {ExitApp(true);return;}
            if(show.WaitOne(0)) Reveal();
            if(day!=DateTime.Today) {day=DateTime.Today;CleanupLogs(false);}
            var updated=File.GetLastWriteTimeUtc(manifest);
            if(!busy && updated!=changed) {changed=updated;Check(false);}
            Refresh();
        };
        Refresh();
        if(!auto || !settings.StartHidden) Reveal();
        timer.Start();
        application.Startup+=(s,e)=>{
            if(settings.Enabled) Toggle(true);
            else Check(false);
        };
        application.Run();
    }
}
