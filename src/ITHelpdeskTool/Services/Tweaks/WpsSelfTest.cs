using System.IO;
using System.Security.Cryptography;
using static ITHelpdeskTool.Services.SelfTestKit;

namespace ITHelpdeskTool.Services.Tweaks;

/// <summary>Cài WPS thật → tắt hộp mời mua khi lưu file → WPS vẫn lưu được → trả lại như cũ. --selftest wps</summary>
public static class WpsSelfTest
{
    public static async Task<int> RunToFileAsync(string path)
    {
        var t = new SelfTestKit();
        var def = TweakCatalog.All.First(x => x.Key == "wps.savepopup");
        var tweak = def.Custom!;
        static string Hash(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));

        await t.Do("wps.missing", () =>
        {
            if (WpsEnv.Installed) return Task.FromResult("máy đã có WPS — bỏ qua");
            Check(!tweak.IsAvailable() && !tweak.IsOn() && tweak.UnavailableText.Contains("Chưa cài"), tweak.UnavailableText);
            return Task.FromResult(tweak.UnavailableText);
        });

        await t.Do("wps.install", async () =>
        {
            if (!WpsEnv.Installed) Need(await Store.WingetService.InstallAsync("Kingsoft.WPSOffice", "WPS Office"));
            WpsEnv.Invalidate();
            Check(WpsEnv.Installed, "cài xong không thấy WPS");
            Check(tweak.IsAvailable() && !tweak.IsOn(), "không thấy thư viện hộp mời mua");
            return string.Join(", ", WpsSavePopup.Libraries());
        });

        // Lưu file qua WPS Writer (COM)
        async Task<string> SaveDoc(string name)
        {
            var doc = Path.Combine(Path.GetTempPath(), name + ".docx");
            File.Delete(doc);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var r = await ProcessRunner.PowerShellAsync($"""
                $w = New-Object -ComObject KWPS.Application
                $d = $w.Documents.Add(); $d.Content.Text = 'thu luu file'; $d.SaveAs('{doc}'); $d.Content.Text = 'lan hai'; $d.Save(); $d.Close(); $w.Quit()
                """, ct: cts.Token);
            Check(File.Exists(doc) && new FileInfo(doc).Length > 2000, $"không lưu được {name}: {r.Text}");
            return $"{new FileInfo(doc).Length} byte";
        }

        await t.Do("wps.save.before", () => SaveDoc("wps-truoc"));

        await t.Do("wps.savepopup", async () =>
        {
            var libs = WpsSavePopup.Libraries();
            var before = libs.Select(Hash).ToList();
            var r = await tweak.ApplyAsync(true);
            Check(r is null, r?.Message ?? "");
            Check(tweak.IsOn() && libs.All(f => !File.Exists(f)), "bật xong thư viện vẫn còn");
            Check(await tweak.ApplyAsync(true) is null && tweak.IsOn(), "bật lần hai lỗi");
            var saved = await SaveDoc("wps-sau");
            Check(tweak.IsOn(), "WPS tự khôi phục thư viện sau khi mở");
            r = await tweak.ApplyAsync(false);
            Check(r is null && !tweak.IsOn(), r?.Message ?? "trả về mặc định xong vẫn báo bật");
            Check(libs.Select(Hash).SequenceEqual(before) && libs.All(f => !File.Exists(f + WpsSavePopup.OffSuffix)), "file trả lại không giống ban đầu");
            return $"{libs.Count} thư viện · lưu file khi đã tắt hộp: {saved}";
        });

        return await t.ToFileAsync(path);
    }
}
