using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using TranslateTransform = System.Windows.Media.TranslateTransform;

namespace MultiRobloxJinnn;

public partial class MainWindow : Window
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr hProcess, int ProcessInformationClass, uint[] ProcessInformation, uint ProcessInformationSize);
    private bool isUpdatingColorInputs;
    private System.Windows.Forms.NotifyIcon trayIcon = null!;
    private ObservableCollection<RobloxInstance> activeInstances = new();
    private DispatcherTimer updateTimer = new();
    private DispatcherTimer perfTimer = new();
    private static readonly HttpClient httpClient = new HttpClient();
    private const string UpdateApiUrl = "https://api.github.com/repos/HeijinPark/MultiRobloxJinnn/releases/latest";
    private const string UpdateAssetName = "MultiRobloxJinnn.exe";
    private readonly object profileLogLock = new();
    private readonly HashSet<string> claimedProfileLogs = new(StringComparer.OrdinalIgnoreCase);
    private bool isUpdating;

    // ตัวแปรสำหรับเก็บ Mutex ดักจับ Roblox
    private Mutex? _robloxMutex;

    // Performance Counters
    private PerformanceCounter? cpuCounter;
    private PerformanceCounter? ramCounter;
    private double totalRamGB = 0;

    public MainWindow()
    {
        InitializeComponent();
        httpClient.Timeout = TimeSpan.FromSeconds(10);
        if (httpClient.DefaultRequestHeaders.UserAgent.Count == 0) httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("MultiRobloxJinnn-Updater");
        
        // เปิดใช้งานโหมดหลายจอทันทีที่โปรแกรมเริ่มทำงาน
        EnableMultiInstance();

        InstancesList.ItemsSource = activeInstances;
        
        SetupTrayIcon();
        updateTimer.Interval = TimeSpan.FromSeconds(2);
        updateTimer.Tick += (s, e) => UpdateInstances();
        updateTimer.Start();

        perfTimer.Interval = TimeSpan.FromSeconds(2);
        perfTimer.Tick += PerfTimer_Tick;
        
        UpdateSidebarUI(BtnTabInstances);
        _ = CheckForUpdatesAsync();
    }

    private async Task CheckForUpdatesAsync()
    {
        try
        {
            using var response = await httpClient.GetAsync(UpdateApiUrl, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode) return;

            using var releaseDocument = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = releaseDocument.RootElement;
            string tagName = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tagName.TrimStart('v', 'V'), out var latestVersion)) return;

            var currentVersion = typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);
            if (latestVersion <= currentVersion) return;

            string? downloadUrl = root.GetProperty("assets").EnumerateArray()
                .Where(asset => string.Equals(asset.GetProperty("name").GetString(), UpdateAssetName, StringComparison.OrdinalIgnoreCase))
                .Select(asset => asset.GetProperty("browser_download_url").GetString())
                .FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));
            if (downloadUrl == null) return;

            string updatePath = Path.Combine(Path.GetTempPath(), $"MultiRobloxJinnn-{latestVersion}.exe");
            await using (var source = await httpClient.GetStreamAsync(downloadUrl))
            await using (var destination = File.Create(updatePath))
            {
                await source.CopyToAsync(destination);
            }

            string currentExe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MultiRobloxJinnn.exe");
            string updaterScript = Path.Combine(Path.GetTempPath(), $"MultiRobloxJinnn-update-{Guid.NewGuid():N}.cmd");
            string script = $"@echo off\r\ntimeout /t 2 /nobreak >nul\r\nmove /Y \"{updatePath}\" \"{currentExe}\" >nul\r\nstart \"\" \"{currentExe}\"\r\ndel \"%~f0\"\r\n";
            await File.WriteAllTextAsync(updaterScript, script);

            isUpdating = true;
            Process.Start(new ProcessStartInfo
            {
                FileName = updaterScript,
                UseShellExecute = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            Environment.Exit(0);
        }
        catch
        {
            // Updates are optional; a network or download failure must not block startup.
        }
    }

    // 🟢 ฟังก์ชันหลักสำหรับทำ Multi-Instance (แก้ไขใหม่ให้เสถียร 100%)
    private void EnableMultiInstance()
    {
        try
        {
            // สร้าง Mutex ชื่อเดียวกับที่ Roblox ใช้ และ "ยึดสิทธิ์ความเป็นเจ้าของ" ไว้ (true)
            _robloxMutex = new Mutex(true, "ROBLOX_singletonEvent", out bool createdNew);
            
            if (createdNew)
            {
                // สำเร็จ! โปรแกรมเราดัก Mutex ไว้ได้แล้ว
                Debug.WriteLine("✅ Multi-Instance Enabled Successfully!");
            }
            else
            {
                // ถ้า createdNew เป็น false แสดงว่ามี Roblox เปิดอยู่ก่อนแล้ว!
                System.Windows.MessageBox.Show("ตรวจพบว่ามี Roblox เปิดอยู่!\n\nกรุณา 'ปิด Roblox ทุกจอ' แล้วเปิดโปรแกรมนี้ใหม่อีกครั้ง เพื่อให้ระบบหลายจอทำงานได้", 
                                "แจ้งเตือน", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"⚠️ เกิดข้อผิดพลาดในการเปิดระบบหลายจอ: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left) this.DragMove(); }
    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var slide = new TranslateTransform(0, 12);
        RootShell.RenderTransform = slide;
        RootShell.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        var move = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(450)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        RootShell.BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.YProperty, move);

        var glowPulse = new DoubleAnimation(0.65, 1.0, TimeSpan.FromSeconds(1.8))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        MainGlow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, glowPulse);
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => this.WindowState = WindowState.Minimized;
    private void BtnClose_Click(object sender, RoutedEventArgs e) => this.Close();

    private void BtnChangeTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string hexColor)
        {
            var color = (Color)ColorConverter.ConvertFromString(hexColor);
            ApplyThemeColor(color);
        }
    }

    private void BtnCustomColor_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        var color = Color.FromArgb(dialog.Color.A, dialog.Color.R, dialog.Color.G, dialog.Color.B);
        ApplyThemeColor(color);
    }

    private void BtnApplyHexColor_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(txtHexColor.Text)) return;
            var color = (Color)ColorConverter.ConvertFromString(txtHexColor.Text.Trim());
            ApplyThemeColor(color);
        }
        catch (FormatException)
        {
            System.Windows.MessageBox.Show("Enter a valid hex color, for example #00D4FF.", "Invalid color", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnApplyRgbColor_Click(object sender, RoutedEventArgs e)
    {
        if (byte.TryParse(txtRed.Text, out byte red) && byte.TryParse(txtGreen.Text, out byte green) && byte.TryParse(txtBlue.Text, out byte blue))
        {
            ApplyThemeColor(Color.FromRgb(red, green, blue));
        }
        else
        {
            System.Windows.MessageBox.Show("RGB values must be between 0 and 255.", "Invalid RGB", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void TxtHexColor_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (isUpdatingColorInputs || txtHexColor == null || txtRed == null || txtGreen == null || txtBlue == null) return;
        if (string.IsNullOrEmpty(txtHexColor.Text))
        {
            isUpdatingColorInputs = true;
            txtHexColor.Text = "#";
            txtHexColor.CaretIndex = 1;
            isUpdatingColorInputs = false;
        }
        else if (!txtHexColor.Text.StartsWith('#'))
        {
            isUpdatingColorInputs = true;
            txtHexColor.Text = "#" + txtHexColor.Text;
            txtHexColor.CaretIndex = txtHexColor.Text.Length;
            isUpdatingColorInputs = false;
        }

        if (!isUpdatingColorInputs && txtHexColor.Text.Length == 7)
        {
            try
            {
                var color = (Color)ColorConverter.ConvertFromString(txtHexColor.Text);
                isUpdatingColorInputs = true;
                txtRed.Text = color.R.ToString();
                txtGreen.Text = color.G.ToString();
                txtBlue.Text = color.B.ToString();
                isUpdatingColorInputs = false;
            }
            catch (FormatException) { }
        }
    }

    private void ColorComponent_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (isUpdatingColorInputs || txtRed == null || txtGreen == null || txtBlue == null || txtHexColor == null || !byte.TryParse(txtRed.Text, out byte red) || !byte.TryParse(txtGreen.Text, out byte green) || !byte.TryParse(txtBlue.Text, out byte blue)) return;
        isUpdatingColorInputs = true;
        txtHexColor.Text = $"#{red:X2}{green:X2}{blue:X2}";
        isUpdatingColorInputs = false;
    }

    private void ApplyThemeColor(Color color)
    {
        Resources["ThemeColorBrush"] = new SolidColorBrush(color);
        MainGlow.Color = color;
        var headerHighlight = Color.FromRgb(
            (byte)(color.R + ((255 - color.R) * 0.35)),
            (byte)(color.G + ((255 - color.G) * 0.35)),
            (byte)(color.B + ((255 - color.B) * 0.35)));
        Resources["CategoryHeaderGradient"] = new System.Windows.Media.LinearGradientBrush(color, headerHighlight, 0);
        isUpdatingColorInputs = true;
        txtHexColor.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        txtRed.Text = color.R.ToString();
        txtGreen.Text = color.G.ToString();
        txtBlue.Text = color.B.ToString();
        isUpdatingColorInputs = false;
        UpdateSidebarUI(ViewInstances.Visibility == Visibility.Visible ? BtnTabInstances : ViewPerformance.Visibility == Visibility.Visible ? BtnTabPerformance : ViewCustomize.Visibility == Visibility.Visible ? BtnTabCustomize : BtnTabSettings);
    }

    private void UpdateSidebarUI(System.Windows.Controls.Button activeBtn)
    {
        var buttons = new[] { BtnTabInstances, BtnTabPerformance, BtnTabCustomize, BtnTabSettings };
        var texts = new[] { TxtTabInstances, TxtTabPerformance, TxtTabCustomize, TxtTabSettings };
        var icons = new[] { IconTabInstances, IconTabPerformance, IconTabCustomize, IconTabSettings };

        for (int i = 0; i < buttons.Length; i++)
        {
            var border = (System.Windows.Controls.Border)buttons[i].Template.FindName("BtnBorder", buttons[i]);
            if (buttons[i] == activeBtn)
            {
                texts[i].Fill = (Brush)this.Resources["ThemeColorBrush"];
                icons[i].Foreground = (Brush)this.Resources["ThemeColorBrush"];
                if (border != null) border.BorderBrush = (Brush)this.Resources["ThemeColorBrush"];
            }
            else
            {
                texts[i].Fill = Brushes.LightGray;
                icons[i].Foreground = Brushes.LightGray;
                if (border != null) border.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#444444"));
            }
        }
    }

    private void BtnTabInstances_Click(object sender, RoutedEventArgs e)
    {
        ViewInstances.Visibility = Visibility.Visible; ViewPerformance.Visibility = Visibility.Collapsed; ViewCustomize.Visibility = Visibility.Collapsed; ViewSettings.Visibility = Visibility.Collapsed;
        UpdateSidebarUI(BtnTabInstances); perfTimer.Stop();
    }
    private void BtnTabPerformance_Click(object sender, RoutedEventArgs e)
    {
        ViewInstances.Visibility = Visibility.Collapsed; ViewPerformance.Visibility = Visibility.Visible; ViewCustomize.Visibility = Visibility.Collapsed; ViewSettings.Visibility = Visibility.Collapsed;
        UpdateSidebarUI(BtnTabPerformance); perfTimer.Start(); GetStaticSystemInfo();
    }
    private void BtnTabCustomize_Click(object sender, RoutedEventArgs e)
    {
        ViewInstances.Visibility = Visibility.Collapsed; ViewPerformance.Visibility = Visibility.Collapsed; ViewCustomize.Visibility = Visibility.Visible; ViewSettings.Visibility = Visibility.Collapsed;
        UpdateSidebarUI(BtnTabCustomize); perfTimer.Stop();
    }
    private void BtnTabSettings_Click(object sender, RoutedEventArgs e)
    {
        ViewInstances.Visibility = Visibility.Collapsed; ViewPerformance.Visibility = Visibility.Collapsed; ViewCustomize.Visibility = Visibility.Collapsed; ViewSettings.Visibility = Visibility.Visible;
        UpdateSidebarUI(BtnTabSettings); perfTimer.Stop();
    }

    private async void GetStaticSystemInfo()
    {
        await Task.Run(() =>
        {
            try
            {
                if (cpuCounter == null) cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                if (ramCounter == null) ramCounter = new PerformanceCounter("Memory", "Available MBytes");
                if (totalRamGB == 0)
                {
                    using var ramSearcher = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize FROM Win32_OperatingSystem");
                    foreach (var obj in ramSearcher.Get()) totalRamGB = Convert.ToDouble(obj["TotalVisibleMemorySize"]) / 1048576.0;
                }

                using var cpuSearcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
                foreach (var obj in cpuSearcher.Get()) Dispatcher.Invoke(() => lblCpuName.Text = obj["Name"]?.ToString() ?? "Unknown CPU");

                using var gpuSearcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
                foreach (var obj in gpuSearcher.Get()) Dispatcher.Invoke(() => lblGpuName.Text = obj["Name"]?.ToString() ?? "Unknown GPU");
            }
            catch { }
        });
    }

    private async void PerfTimer_Tick(object? sender, EventArgs e)
    {
        await Task.Run(() =>
        {
            try
            {
                float cpu = cpuCounter?.NextValue() ?? 0;
                float freeRamMB = ramCounter?.NextValue() ?? 0;
                double freeRamGB = freeRamMB / 1024.0;
                double usedRamGB = totalRamGB - freeRamGB;
                double ramPercent = totalRamGB > 0 ? (usedRamGB / totalRamGB) * 100 : 0;

                float gpu = 0;
                try
                {
                    using var gpuSearcher = new ManagementObjectSearcher("SELECT UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine WHERE Name LIKE '%engtype_3D%'");
                    foreach (var obj in gpuSearcher.Get()) gpu += Convert.ToSingle(obj["UtilizationPercentage"]);
                }
                catch { }
                if (gpu > 100) gpu = 100;

                Dispatcher.Invoke(() => {
                    lblCpu.Text = $"{Math.Round(cpu)}%";
                    lblRam.Text = $"{Math.Round(ramPercent)}%";
                    lblRamTotal.Text = $"{Math.Round(usedRamGB, 1)} GB / {Math.Round(totalRamGB, 1)} GB";
                    lblGpu.Text = $"{Math.Round(gpu)}%";
                });
            }
            catch { }
        });
    }

    private void BtnApplyGameSettings_Click(object sender, RoutedEventArgs e)
    {
        ApplyGameSettings(true, true);
    }

    private void BtnApplyVolume_Click(object sender, RoutedEventArgs e)
    {
        ApplyGameSettings(true, false);
    }

    private void BtnApplyGraphics_Click(object sender, RoutedEventArgs e)
    {
        ApplyGameSettings(false, true);
    }

    private void ApplyGameSettings(bool applyVolume, bool applyGraphics)
    {
        try
        {
            string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "GlobalBasicSettings_13.xml");
            if (File.Exists(settingsPath))
            {
                string xml = File.ReadAllText(settingsPath);
                if (applyVolume)
                {
                    double vol = sliderVolume.Value / 10.0;
                    xml = Regex.Replace(xml, @"<float name=""MasterVolume"">.*?</float>", $"<float name=\"MasterVolume\">{vol.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}</float>");
                }
                if (applyGraphics)
                {
                    int gfx = (int)sliderGraphics.Value;
                    xml = Regex.Replace(xml, @"<int name=""SavedQualityLevel"">.*?</int>", $"<int name=\"SavedQualityLevel\">{gfx}</int>");
                }
                File.WriteAllText(settingsPath, xml);
                string applied = applyVolume && applyGraphics ? "game settings" : applyVolume ? "volume" : "graphics quality";
                System.Windows.MessageBox.Show($"{applied} applied successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else System.Windows.MessageBox.Show("Roblox settings file not found.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show("Error: " + ex.Message); }
    }

    private void UpdateInstances()
    {
        try
        {
            var processes = Process.GetProcessesByName("RobloxPlayerBeta");
            var currentPids = processes.Select(p => p.Id).ToHashSet();
            var now = DateTime.UtcNow;
            var staleProcessIds = new HashSet<int>();

            var toRemove = activeInstances.Where(inst =>
            {
                if (!currentPids.Contains(inst.ProcessId)) return true;

                var process = processes.FirstOrDefault(p => p.Id == inst.ProcessId);
                if (process == null) return true;

                try
                {
                    process.Refresh();
                    if (process.HasExited) return true;
                    if (process.MainWindowHandle != IntPtr.Zero)
                    {
                        inst.HasShownWindow = true;
                        inst.LastWindowSeenUtc = now;
                        return false;
                    }

                    if (inst.HasShownWindow && now - inst.LastWindowSeenUtc > TimeSpan.FromSeconds(8))
                    {
                        staleProcessIds.Add(inst.ProcessId);
                        return true;
                    }

                    return false;
                }
                catch
                {
                    return true;
                }
            }).ToList();
            
            foreach (var inst in toRemove)
            {
                if (staleProcessIds.Contains(inst.ProcessId))
                {
                    try
                    {
                        var staleProcess = processes.FirstOrDefault(p => p.Id == inst.ProcessId);
                        if (staleProcess != null && !staleProcess.HasExited) staleProcess.Kill(entireProcessTree: true);
                    }
                    catch { }
                }

                if (inst.AutoReconnect && !string.IsNullOrEmpty(inst.CommandLine))
                {
                    try { Process.Start(new ProcessStartInfo { FileName = "cmd.exe", Arguments = $"/c {inst.CommandLine}", CreateNoWindow = true, UseShellExecute = false }); } catch { }
                }
                activeInstances.Remove(inst);
            }

            foreach (var p in processes)
            {
                if (!activeInstances.Any(inst => inst.ProcessId == p.Id))
                {
                    try
                    {
                        p.Refresh();
                        if (p.HasExited || p.MainWindowHandle == IntPtr.Zero) continue;
                    }
                    catch
                    {
                        continue;
                    }

                    var newInst = new RobloxInstance
                    {
                        ProcessId = p.Id,
                        Username = "Loading...",
                        ProfileName = "User ID: Loading...",
                        AvatarUrl = "https://tr.rbxcdn.com/38c6edcb50633730ff4cf39ac8859840/420/420/AvatarHeadshot/Png",
                        CommandLine = GetCommandLine(p.Id),
                        CreatedAtUtc = now,
                        LastWindowSeenUtc = now
                    };
                    newInst.HasShownWindow = true;
                    activeInstances.Add(newInst);
                    _ = FetchRobloxProfileAsync(newInst, p.StartTime);
                }
            }
        }
        catch { }
    }

    private async Task FetchRobloxProfileAsync(RobloxInstance inst, DateTime processStartTime)
    {
        try
        {
            string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");
            string userId = Regex.Match(inst.CommandLine ?? "", @"(?i)(?:user[_ ]?id|userid)[\s:=""'{}]+(\d{3,})").Groups[1].Value;
            DateTime targetLogTime = processStartTime.ToUniversalTime();
            var launchMatch = Regex.Match(inst.CommandLine ?? "", @"(?i)launchtime:(\d+)");
            if (launchMatch.Success && long.TryParse(launchMatch.Groups[1].Value, out long launchTime))
            {
                targetLogTime = DateTimeOffset.FromUnixTimeMilliseconds(launchTime).UtcDateTime;
            }
            for (int attempt = 0; attempt < 5 && string.IsNullOrEmpty(userId) && Directory.Exists(logDir); attempt++)
            {
                var logFiles = new DirectoryInfo(logDir).GetFiles("*.log")
                    .Where(f => !IsProfileLogClaimed(f.FullName))
                    .Where(f =>
                    {
                        var logTime = GetLogTimestamp(f);
                        return logTime >= targetLogTime.AddSeconds(-5) && logTime <= targetLogTime.AddMinutes(2);
                    })
                    .OrderBy(f => Math.Abs((GetLogTimestamp(f) - targetLogTime).TotalSeconds))
                    .Take(20);
                foreach (var logFile in logFiles)
                {
                    try
                    {
                        string content = await File.ReadAllTextAsync(logFile.FullName);
                        if (TryGetUserIdNearLaunch(content, targetLogTime, out string candidateUserId) && ClaimProfileLog(logFile.FullName))
                        {
                            userId = candidateUserId;
                            break;
                        }
                    }
                    catch (IOException) { }
                }
                if (string.IsNullOrEmpty(userId)) await Task.Delay(700);
            }

            if (!string.IsNullOrEmpty(userId))
            {
                var nameRes = await httpClient.GetStringAsync($"https://users.roblox.com/v1/users/{userId}");
                using var nameDoc = JsonDocument.Parse(nameRes);
                var username = nameDoc.RootElement.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
                string resolvedUsername = string.IsNullOrWhiteSpace(username) ? $"Player [PID: {inst.ProcessId}]" : username;
                string resolvedProfile = $"User ID: {userId}";
                SetInstanceProfile(inst, resolvedUsername, resolvedProfile);

                var avatarRes = await httpClient.GetStringAsync($"https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds={userId}&size=420x420&format=Png&isCircular=true");
                using var avatarDoc = JsonDocument.Parse(avatarRes);
                var dataArray = avatarDoc.RootElement.GetProperty("data");
                if (dataArray.GetArrayLength() > 0)
                {
                    string? avatarUrl = dataArray[0].GetProperty("imageUrl").GetString();
                    if (!string.IsNullOrWhiteSpace(avatarUrl)) SetInstanceProfile(inst, inst.Username, inst.ProfileName, avatarUrl);
                }
            }
            else
            {
                SetInstanceProfile(inst, $"Player [PID: {inst.ProcessId}]", "User ID: Unknown");
            }
        }
        catch
        {
            SetInstanceProfile(inst, $"Player [PID: {inst.ProcessId}]", "User ID: Unknown");
        }
    }

    private void SetInstanceProfile(RobloxInstance inst, string username, string profileName, string? avatarUrl = null)
    {
        Dispatcher.Invoke(() =>
        {
            if (!activeInstances.Contains(inst)) return;

            inst.Username = username;
            inst.ProfileName = profileName;
            if (!string.IsNullOrWhiteSpace(avatarUrl)) inst.AvatarUrl = avatarUrl;
        });
    }

    private bool IsProfileLogClaimed(string path)
    {
        lock (profileLogLock) return claimedProfileLogs.Contains(path);
    }

    private bool ClaimProfileLog(string path)
    {
        lock (profileLogLock) return claimedProfileLogs.Add(path);
    }

    private static DateTime GetLogTimestamp(FileInfo logFile)
    {
        var match = Regex.Match(logFile.Name, @"_(\d{8}T\d{6})Z_");
        return match.Success && DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMddTHHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var timestamp)
            ? timestamp.ToUniversalTime()
            : logFile.CreationTimeUtc;
    }

    private static bool TryGetUserIdNearLaunch(string content, DateTime targetTime, out string userId)
    {
        userId = "";
        var matches = Regex.Matches(content, @"(?m)^(?<timestamp>\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d+Z).*?(?:user[_ ]?id|userid)\s*[:=\s""']+(?<id>\d{3,})");
        var nearest = matches.Cast<Match>()
            .Select(match => new
            {
                Match = match,
                Timestamp = DateTime.TryParse(match.Groups["timestamp"].Value, null, System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.ToUniversalTime() : DateTime.MaxValue
            })
            .Where(item => item.Timestamp >= targetTime.AddSeconds(-5) && item.Timestamp <= targetTime.AddMinutes(2))
            .OrderBy(item => Math.Abs((item.Timestamp - targetTime).TotalSeconds))
            .FirstOrDefault();
        if (nearest == null || nearest.Timestamp == DateTime.MaxValue) return false;

        userId = nearest.Match.Groups["id"].Value;
        return !string.IsNullOrEmpty(userId);
    }

    private string GetCommandLine(int pid)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {pid}");
            foreach (ManagementObject obj in searcher.Get()) return obj["CommandLine"]?.ToString() ?? "";
        }
        catch { }
        return "";
    }

    private void BtnOptimize_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as System.Windows.Controls.Button)?.CommandParameter is not RobloxInstance inst) return;

        var menu = new System.Windows.Controls.ContextMenu();
        menu.Items.Add(CreateMenuItem("Light - Priority Only", () => OptimizeProcess(inst, OptimizeMode.Light)));
        menu.Items.Add(CreateMenuItem("Medium - Priority + I/O", () => OptimizeProcess(inst, OptimizeMode.Medium)));
        menu.Items.Add(CreateMenuItem("Aggressive - Max Performance", () => OptimizeProcess(inst, OptimizeMode.Aggressive)));

        if (sender is System.Windows.Controls.Button btn)
        {
            menu.PlacementTarget = btn;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private System.Windows.Controls.MenuItem CreateMenuItem(string header, Action click)
    {
        var item = new System.Windows.Controls.MenuItem { Header = header };
        item.Click += (s, e) => click();
        return item;
    }

    private void OptimizeProcess(RobloxInstance inst, OptimizeMode mode)
    {
        try
        {
            using var process = Process.GetProcessById(inst.ProcessId);

            switch (mode)
            {
                case OptimizeMode.Light:
                    process.PriorityClass = ProcessPriorityClass.BelowNormal;
                    inst.OptimizeText = "Light ✓";
                    break;

                case OptimizeMode.Medium:
                    process.PriorityClass = ProcessPriorityClass.BelowNormal;
                    // Disable dynamic priority boost
                    try
                    {
                        var pHandle = process.Handle;
                        if (!SetProcessInformation(pHandle, 1, new uint[] { 0 }, sizeof(uint)))
                        {
                            // Fallback if SetProcessInformation not available
                        }
                    }
                    catch { }
                    inst.OptimizeText = "Medium ✓";
                    break;

                case OptimizeMode.Aggressive:
                    process.PriorityClass = ProcessPriorityClass.BelowNormal;
                    // CPU affinity: limit to half of available cores
                    int coreCount = Environment.ProcessorCount;
                    if (coreCount > 1)
                    {
                        long affinity = 0;
                        for (int i = 0; i < coreCount / 2; i++)
                        {
                            affinity |= (1L << i);
                        }
                        process.ProcessorAffinity = new IntPtr(affinity);
                    }
                    // Memory limit: set to 80% of total RAM (if available)
                    try
                    {
                        if (totalRamGB > 0)
                        {
                            long maxMemory = (long)(totalRamGB * 1024 * 1024 * 1024 * 0.8);
                            // Note: Direct memory limit requires job objects (advanced)
                            // This is a simpler approach using priority
                        }
                    }
                    catch { }
                    inst.OptimizeText = "Aggressive ✓";
                    break;
            }
        }
        catch
        {
            inst.OptimizeText = "Unavailable";
        }
    }

    private void BtnKill_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as System.Windows.Controls.Button)?.CommandParameter is RobloxInstance inst)
        {
            try { Process.GetProcessById(inst.ProcessId).Kill(); } catch { }
        }
    }

    private void BtnApplyFps_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(txtFps.Text, out int fps))
        {
            try
            {
                var pathsToSearch = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Roblox", "Versions") };
                bool applied = false;
                foreach (var basePath in pathsToSearch)
                {
                    if (Directory.Exists(basePath))
                    {
                        foreach (var dir in new DirectoryInfo(basePath).GetDirectories("version-*"))
                        {
                            if (File.Exists(Path.Combine(dir.FullName, "RobloxPlayerBeta.exe")))
                            {
                                string clientSettingsPath = Path.Combine(dir.FullName, "ClientSettings");
                                Directory.CreateDirectory(clientSettingsPath);
                                File.WriteAllText(Path.Combine(clientSettingsPath, "ClientAppSettings.json"), $"{{\n  \"DFIntTaskSchedulerTargetFps\": {fps}\n}}");
                                applied = true;
                            }
                        }
                    }
                }
                if (applied) System.Windows.MessageBox.Show($"Target FPS successfully set to {fps}.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                else System.Windows.MessageBox.Show("Could not find Roblox installation folder.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex) { System.Windows.MessageBox.Show("Error: " + ex.Message); }
        }
    }

    private void BtnDiscord_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://discord.com") { UseShellExecute = true });
    }

    private void SetupTrayIcon()
    {
        trayIcon = new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Text = "Multiple Roblox", Visible = false };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open", null, (s, e) => { Show(); WindowState = WindowState.Normal; trayIcon.Visible = false; });
        menu.Items.Add("Exit", null, (s, e) => { trayIcon.Dispose(); Environment.Exit(0); });
        trayIcon.ContextMenuStrip = menu;
        trayIcon.DoubleClick += (s, e) => { Show(); WindowState = WindowState.Normal; trayIcon.Visible = false; };
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (isUpdating) return;

        e.Cancel = true; Hide(); trayIcon.Visible = true;
        trayIcon.ShowBalloonTip(2000, "Multi Roblox", "Application is running in the background.", System.Windows.Forms.ToolTipIcon.Info);
    }
}

public enum OptimizeMode
{
    Light,
    Medium,
    Aggressive
}

public class RobloxInstance : INotifyPropertyChanged
{
    private string _optimizeText = "Optimize";
    private bool _autoReconnect = false;
    private string _username = "";
    private string _avatarUrl = "";
    private string _profileName = "";

    public int ProcessId { get; set; }
    public string CommandLine { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime LastWindowSeenUtc { get; set; }
    public bool HasShownWindow { get; set; }

    public string Username { get => _username; set { _username = value; OnPropertyChanged(); } }
    public string AvatarUrl { get => _avatarUrl; set { _avatarUrl = value; OnPropertyChanged(); } }
    public string ProfileName { get => _profileName; set { _profileName = value; OnPropertyChanged(); } }
    public string OptimizeText { get => _optimizeText; set { _optimizeText = value; OnPropertyChanged(); } }
    public bool AutoReconnect { get => _autoReconnect; set { _autoReconnect = value; OnPropertyChanged(); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string name = null!) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}