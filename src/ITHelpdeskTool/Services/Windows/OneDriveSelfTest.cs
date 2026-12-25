using System.IO;
using System.Net.Http;
using ITHelpdeskTool.Services.Policy;
using Microsoft.Win32;
using static ITHelpdeskTool.Services.SelfTestKit;

namespace ITHelpdeskTool.Services.Windows;

/// <summary>Chặn thật OneDrive bằng policy (HKLM, HKCU) rồi kiểm tra → mở chặn → đọc lại. --selftest onedrive</summary>
public static class OneDriveSelfTest
{
    public static async Task<int> RunToFileAsync(string path)
    {
        var t = new SelfTestKit();
        var logs = new List<string>();
        void L(string s) { lock (logs) logs.Add(s); }
        string All() { lock (logs) { var s = string.Join(" / ", logs); logs.Clear(); return s; } }
        const string key = OneDriveService.PolicyKey;
        static object? Read(RegistryKey root, string name) { using var k = root.OpenSubKey(key); return k?.GetValue(name); }
        static void Set(RegistryKey root, string name, object v) { using var k = root.CreateSubKey(key, writable: true); k.SetValue(name, v); }

        await t.Do("onedrive.value", () =>
        {
            foreach (var (v, want) in new (object?, bool)[] { (null, false), (0, false), (1, true), (2, true), (0L, false), (1L, true), ("0", false), ("", false), ("1", true) })
                Check(OneDriveService.IsBlocking(v) == want, $"{v ?? "null"} phải là {want}");
            return Task.FromResult("OK");
        });

        await t.Do("onedrive.check.clean", async () =>
        {
            Check(OneDriveService.ReadBlocks().Count == 0, "máy test đã bị chặn sẵn");
            var r = await OneDriveService.CheckAsync(L, CancellationToken.None);
            Check(r.Ok && r.Message.Contains("không bị chặn"), r.Message);
            var u = await OneDriveService.UnblockAsync(L, CancellationToken.None);
            Check(u.Ok && !u.NeedsRestart, "không bị chặn mà vẫn đòi khởi động lại: " + u.Message);
            return $"{r.Message} · {All()}";
        });

        // Chặn bằng chính mục Policy "Tắt OneDrive" của app
        await t.Do("onedrive.policy", async () =>
        {
            var p = PolicyCatalog.All.First(x => x.Key == "app.onedrive");
            Need(PolicyService.Apply(p, true, null));
            var r = await OneDriveService.CheckAsync(L, CancellationToken.None);
            Check(!r.Ok && r.Message.Contains("ĐANG BỊ CHẶN") && r.Message.Contains("HKLM"), r.Message);
            var rs = await OneDriveService.ResetAsync(L, CancellationToken.None);
            Check(!rs.Ok && rs.Message.Contains("bị chặn"), "đặt lại khi đang bị chặn: " + rs.Message);
            var u = await OneDriveService.UnblockAsync(L, CancellationToken.None);
            Check(u.Ok && u.NeedsRestart, u.Message);
            Check(!PolicyService.ReadStates(null)["app.onedrive"], "mục Policy vẫn báo đang bật");
            return $"{r.Message} → {u.Message} · {All()}";
        });

        // Cả 4 giá trị chặn; chính sách khác trong cùng khoá và giá trị 0 phải còn nguyên
        await t.Do("onedrive.keepothers", async () =>
        {
            RegistryKey[] roots = [Registry.LocalMachine, ActiveUser.Registry];
            try
            {
                foreach (var root in roots)
                {
                    Set(root, "DisableFileSyncNGSC", 1);
                    Set(root, "DisableFileSync", 1);
                    Set(root, "KFMBlockOptIn", 1);
                }
                Check(OneDriveService.ReadBlocks().Count == 4, $"thấy {OneDriveService.ReadBlocks().Count}/4 giá trị chặn");
                var u = await OneDriveService.UnblockAsync(L, CancellationToken.None);
                Check(u.Ok && OneDriveService.ReadBlocks().Count == 0, u.Message);
                foreach (var root in roots)
                {
                    Check(Read(root, "DisableFileSyncNGSC") is null && Read(root, "DisableFileSync") is null, $"{root.Name}: giá trị chặn còn");
                    Check(Read(root, "KFMBlockOptIn") is 1, $"{root.Name}: mất chính sách khác");
                }
                Set(Registry.LocalMachine, "DisableFileSyncNGSC", 0);
                await OneDriveService.UnblockAsync(L, CancellationToken.None);
                Check(Read(Registry.LocalMachine, "DisableFileSyncNGSC") is 0, "giá trị 0 (không chặn) bị xoá nhầm");
                return $"{u.Message} · {All()}";
            }
            finally
            {
                foreach (var root in roots)
                {
                    using var k = root.OpenSubKey(key, writable: true);
                    foreach (var n in new[] { "DisableFileSyncNGSC", "DisableFileSync", "KFMBlockOptIn" }) k?.DeleteValue(n, false);
                }
            }
        });

        // Chưa cài thì phải báo rõ; sau đó cài OneDrive thật (bộ cài Microsoft, cho cả máy) rồi đặt lại
        await t.Do("onedrive.reset.missing", async () =>
        {
            if (OneDriveService.FindExe() is not null) return "máy đã có OneDrive — bỏ qua";
            var r = await OneDriveService.ResetAsync(L, CancellationToken.None);
            Check(!r.Ok && r.Message.Contains("chưa cài"), r.Message);
            return r.Message;
        });

        await t.Do("onedrive.install", async () =>
        {
            if (OneDriveService.FindExe() is { } had) return had;
            var setup = Path.Combine(Path.GetTempPath(), "OneDriveSetup.exe");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) })
                await File.WriteAllBytesAsync(setup, await http.GetByteArrayAsync("https://go.microsoft.com/fwlink/?linkid=844652"));
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            var r = await ProcessRunner.ConsoleAsync(setup, "/silent /allusers", cts.Token);
            Check(OneDriveService.FindExe() is not null, $"cài xong không thấy OneDrive.exe (mã {r.ExitCode})");
            return $"mã {r.ExitCode} · {OneDriveService.FindExe()}";
        });

        await t.Do("onedrive.reset", async () =>
        {
            All();
            using var tok = ActiveUser.PrimaryToken(unelevated: true);
            var r = await OneDriveService.ResetAsync(L, CancellationToken.None);
            var c = await OneDriveService.CheckAsync(L, CancellationToken.None);
            var detail = $"token explorer={tok is not null} · {r.Message} · {c.Message} · {All()}";
            Check(r.Ok, detail);
            return detail;
        });

        return await t.ToFileAsync(path);
    }
}
