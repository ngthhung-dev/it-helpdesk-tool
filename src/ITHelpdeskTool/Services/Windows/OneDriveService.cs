using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using ITHelpdeskTool.Services.SysConfig;
using Microsoft.Win32;

namespace ITHelpdeskTool.Services.Windows;

/// <summary>Một giá trị policy đang chặn OneDrive (của cả máy hoặc của người đang đăng nhập).</summary>
public sealed record OneDriveBlock(bool Machine, string Name, string Value)
{
    public string Where => Machine ? "cả máy (HKLM)" : $"tài khoản {ActiveUser.Name} (HKCU)";
}

/// <summary>
/// Tìm và mở chặn OneDrive: OneDrive còn trên máy nhưng bấm không lên vì policy DisableFileSyncNGSC / DisableFileSync.
/// Mục Policy "Tắt OneDrive" của app cũng đặt đúng giá trị này.
/// </summary>
public static class OneDriveService
{
    public const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\OneDrive";
    private static readonly string[] BlockNames = ["DisableFileSyncNGSC", "DisableFileSync"];

    // ================= Đọc =================
    /// <summary>Giá trị khác 0 là đang chặn.</summary>
    internal static bool IsBlocking(object? value) => value switch
    {
        null => false,
        int i => i != 0,
        long l => l != 0,
        string s => s.Trim().Length > 0 && !(long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n == 0),
        _ => false,
    };

    private static RegistryKey Root(bool machine) => machine ? Registry.LocalMachine : ActiveUser.Registry;

    public static List<OneDriveBlock> ReadBlocks()
    {
        var list = new List<OneDriveBlock>();
        foreach (var machine in new[] { true, false })
        {
            using var k = Root(machine).OpenSubKey(PolicyKey);
            foreach (var name in BlockNames)
                if (k?.GetValue(name) is { } v && IsBlocking(v))
                    list.Add(new OneDriveBlock(machine, name, Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""));
        }
        return list;
    }

    /// <summary>OneDrive.exe đang có trên máy: cài cho cả máy, hoặc trong hồ sơ người đang đăng nhập.</summary>
    public static string? FindExe() => new[]
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft OneDrive\OneDrive.exe"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft OneDrive\OneDrive.exe"),
        Path.Combine(ActiveUser.Folder(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\OneDrive\OneDrive.exe"),
    }.FirstOrDefault(File.Exists);

    public static bool IsRunning()
    {
        var list = Process.GetProcessesByName("OneDrive");
        foreach (var p in list) p.Dispose();
        return list.Length > 0;
    }

    /// <summary>Nơi quản lý máy (domain, Entra ID, Intune) — policy từ đó có thể tự đặt lại. Rỗng = máy không do công ty quản lý.</summary>
    private static async Task<string> ManagedByAsync(CancellationToken ct)
    {
        var by = new List<string>();
        if (Wmi.First("SELECT Domain, PartOfDomain FROM Win32_ComputerSystem") is { } cs && cs.Bool("PartOfDomain") == true)
            by.Add($"domain {cs.Str("Domain")}");
        try
        {
            var ds = await ProcessRunner.ConsoleAsync("dsregcmd.exe", "/status", ct);
            if (Regex.IsMatch(ds.Output, @"AzureAdJoined\s*:\s*YES", RegexOptions.IgnoreCase)) by.Add("Entra ID (Azure AD)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"dsregcmd lỗi: {ex.Message}"); }
        using var enroll = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Enrollments");
        foreach (var id in enroll?.GetSubKeyNames() ?? [])
        {
            using var k = enroll!.OpenSubKey(id);
            if (k?.GetValue("ProviderID") as string != "MS DM Server") continue;
            by.Add("Intune");
            break;
        }
        return string.Join(", ", by);
    }

    private static async Task LogManagedAsync(Action<string> log, CancellationToken ct)
    {
        var by = await ManagedByAsync(ct);
        if (by.Length > 0)
            log($"! Máy do công ty quản lý ({by}): nếu chặn đến từ chính sách công ty thì nó có thể tự quay lại, phải sửa ở phía công ty.");
    }

    // ================= Kiểm tra (chỉ đọc) =================
    public static async Task<OpResult> CheckAsync(Action<string> log, CancellationToken ct)
    {
        var exe = FindExe();
        var running = IsRunning();
        log(exe is null ? "OneDrive.exe: không tìm thấy" : $"OneDrive.exe: {exe} ({FileVersionInfo.GetVersionInfo(exe).FileVersion})");
        log($"Tiến trình OneDrive: {(running ? "đang chạy" : "không chạy")}");

        var blocks = ReadBlocks();
        foreach (var b in blocks) log($"Chặn: {b.Name} = {b.Value} · {b.Where}");
        if (blocks.Count == 0) log($"Không có giá trị chặn nào trong {PolicyKey} (HKLM và HKCU của {ActiveUser.Name})");
        else await LogManagedAsync(log, ct);

        if (blocks.Count > 0)
            return OpResult.Fail($"OneDrive ĐANG BỊ CHẶN ở {string.Join(" và ", blocks.Select(b => b.Where).Distinct())}." +
                                 (exe is null ? " Máy cũng chưa cài OneDrive." : "") + " Chạy “Mở chặn OneDrive” để gỡ.");
        if (exe is null) return OpResult.Success("OneDrive không bị chặn, nhưng máy chưa cài OneDrive — cài ở trang App Store.");
        return OpResult.Success(running
            ? "OneDrive không bị chặn và đang chạy."
            : "OneDrive không bị chặn, nhưng chưa chạy. Mở OneDrive từ Start; nếu vẫn không lên thì chạy “Đặt lại OneDrive”.");
    }

    // ================= Mở chặn =================
    /// <summary>Chỉ xoá đúng các giá trị đang chặn, giữ nguyên các chính sách OneDrive khác trong cùng khoá.</summary>
    public static async Task<OpResult> UnblockAsync(Action<string> log, CancellationToken ct)
    {
        var blocks = ReadBlocks();
        if (blocks.Count == 0)
            return OpResult.Success("OneDrive không bị chặn, không có gì phải gỡ." + (FindExe() is null ? " Máy chưa cài OneDrive — cài ở trang App Store." : ""));

        var errors = new List<string>();
        foreach (var b in blocks)
        {
            try
            {
                using var k = Root(b.Machine).OpenSubKey(PolicyKey, writable: true);
                k?.DeleteValue(b.Name, throwOnMissingValue: false);
                log($"Đã xoá {b.Name} (đang là {b.Value}) · {b.Where}");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
            {
                errors.Add($"{b.Where}: không có quyền ghi registry");
                log($"! {b.Name} · {b.Where}: không có quyền — hãy chạy app bằng quyền Administrator");
            }
            catch (Exception ex) { errors.Add($"{b.Where}: {ex.Message}"); log($"! {b.Name} · {b.Where}: {ex.Message}"); }
        }

        // Đọc lại để chắc chắn đã gỡ
        var left = ReadBlocks();
        await LogManagedAsync(log, ct);
        if (left.Count > 0)
            return OpResult.Fail($"Chưa mở chặn được: còn {string.Join(", ", left.Select(b => $"{b.Name} ở {b.Where}"))}." +
                                 (errors.Count > 0 ? " Lỗi: " + string.Join("; ", errors.Distinct()) : ""));
        return OpResult.Success("Đã mở chặn OneDrive (đã đọc lại, không còn giá trị chặn). Khởi động lại máy rồi mở OneDrive từ Start." +
                                (FindExe() is null ? " Máy chưa cài OneDrive — cài ở trang App Store." : ""), true);
    }

    // ================= Đặt lại =================
    /// <summary>OneDrive.exe /reset rồi mở lại. OneDrive không chạy được bằng quyền admin nên chạy bằng quyền thường của người đang đăng nhập.</summary>
    public static async Task<OpResult> ResetAsync(Action<string> log, CancellationToken ct)
    {
        if (ReadBlocks().Count > 0) return OpResult.Fail("OneDrive đang bị chặn — chạy “Mở chặn OneDrive” và khởi động lại máy trước.");
        if (FindExe() is not { } exe) return OpResult.Fail("Máy chưa cài OneDrive — cài ở trang App Store.");

        log($"> \"{exe}\" /reset (quyền thường của {ActiveUser.Name})");
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            limit.CancelAfter(TimeSpan.FromSeconds(30));   // sau khi đặt lại, tiến trình này thường ở lại làm OneDrive chứ không thoát
            try
            {
                if (await ActiveUser.RunAsUserAsync($"\"{exe}\" /reset", ct: limit.Token, unelevated: true) is not { } code)
                    return OpResult.Fail($"Không chạy được OneDrive dưới tài khoản {ActiveUser.Name}. Thử nhấn Win+R và chạy: \"{exe}\" /reset");
                log($"Mã thoát {code}");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { log("Tiến trình OneDrive vẫn mở sau khi đặt lại — không chờ thêm"); }
        }

        // Bình thường OneDrive tự mở lại sau khi đặt lại; không thấy thì mở giúp
        for (var i = 0; i < 15 && !IsRunning(); i++) await Task.Delay(1000, ct);
        if (!IsRunning())
        {
            log("OneDrive chưa tự mở lại — mở giúp");
            using var token = ActiveUser.PrimaryToken(unelevated: true);
            if (token is not null) ActiveUser.StartAs(token, $"\"{exe}\"");
            for (var i = 0; i < 10 && !IsRunning(); i++) await Task.Delay(1000, ct);
        }
        return IsRunning()
            ? OpResult.Success("Đã đặt lại OneDrive, OneDrive đang chạy. Đăng nhập lại nếu được hỏi; lần đồng bộ đầu có thể lâu.")
            : OpResult.Fail("Đã chạy lệnh đặt lại nhưng OneDrive chưa mở lên. Mở OneDrive từ Start; nếu vẫn không lên thì cài lại ở trang App Store.");
    }
}
