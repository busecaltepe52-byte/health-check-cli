using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;

namespace UrlChecker;

public class CheckResult
{
    public string Url { get; set; } = string.Empty;
    public int? Status { get; set; }
    public long Duration { get; set; }
    public int Attempt { get; set; }
    public bool Ok { get; set; }
    public string? Error { get; set; }
}
public class UrlCheckerService
{
    private const int MaxRetries = 3;
    private const int RetryDelayMs = 1000;
    private const int TimeOutMs= 8000;
    private const int MaxParallelism = 5;// aymı anda kaç kez istek atıcak
    private static readonly HttpClient HttpClient = new HttpClient();
    private readonly Action<string> _log;
    public UrlCheckerService( Action<string>?log = null)
    {
        _log = log ?? Console.WriteLine;
    }
     public async Task<CheckResult> CheckUrlAsync(string url)
    {
        var startTime = DateTime.UtcNow;
        string? lastError = null;

        for(int attempt=1; attempt < MaxRetries;attempt++)
        {
            using var cts = new CancellationTokenSource(TimeOutMs);
            try
            {
                _log($"[{url}] Deneme {attempt}/{MaxRetries} başlatıldı");
                var response = await HttpClient.GetAsync(url, cts.Token);
                var duration = (long)(DateTime.UtcNow - startTime).TotalMilliseconds;
                _log($"[{url}] Başarılı-Status {(int)response.StatusCode},Süre: {duration}ms");
                return new CheckResult
                {
                    Url = url,
                    Status = (int)response.StatusCode,
                    Duration = duration,
                    Attempt = attempt,
                    Ok = (int)response.StatusCode == 200,
                    Error=null
                };
            }
            catch(OperationCanceledException)
            {
                lastError = "Zaman aşımı";
                _log($"[{url}] Deneme {attempt} ZAMAN AŞIMINA UĞRADI");
            }
            catch(Exception ex)
            {
                lastError = ex.Message;
                _log($"[{url}] Deneme {attempt} hata: {ex.Message}");

            }
            if(attempt<MaxRetries)
            {
                await Task.Delay(RetryDelayMs);
            }
        }
        _log($"[{url}] Tüm denemeler başarısız oldu");

        return new CheckResult
        {
            Url = url,
            Status = null,
            Duration = (long)(DateTime.UtcNow - startTime).TotalMilliseconds,
            Attempt = MaxRetries,
            Ok = false,
            Error = lastError
        };

     }
     public async Task<List<CheckResult>> CheckUrlsAsync(IEnumerable<string>urls)
    {
        using var semaphore = new SemaphoreSlim(MaxParallelism);
        var tasks = urls.Select(async url=>
        {
            await semaphore.WaitAsync();
            try
            {
                return await CheckUrlAsync(url);
            }
            finally
            {
                semaphore.Release();
            }
        });
        var results = await Task.WhenAll(tasks);
        return results.ToList();
        
    }

}
class Program
{
    static async Task Main(string[]args)
    {
        var logFilePath = Path.Combine(AppContext.BaseDirectory, "urlcheck.log");
        using var logWriter = new StreamWriter(logFilePath, append: true) { AutoFlush = true };
        void Log(string message)
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - {message}";
            Console.WriteLine(line);
            logWriter.WriteLine(line);
        }
        var urls = args.Length > 0 ? args.ToList() : new List<string>
        {
            "https://example.com",
            "https://www.google.com",
            "https://httpstat.us/500"
        };
        while (true)
        {
            var checker = new UrlCheckerService(Log);
            Log($"Toplam {urls.Count} URL kontrol edilecek...");
            var results = await checker.CheckUrlsAsync(urls);
            Console.WriteLine("\n=== SONUÇLAR ===");
            foreach (var r in results)
            {
                Console.WriteLine($"URL: {r.Url}");
                Console.WriteLine($"Status : {r.Status?.ToString() ?? "N/A"}");
                Console.WriteLine($"Süre : {r.Duration}ms");
                Console.WriteLine($"Deneme : {r.Attempt}");
                Console.WriteLine($"Durum : {(r.Ok ? "Başarılı" : "Başarısız")}");
                Console.WriteLine();
            }


            var successCount = results.Count(r => r.Ok);
            Console.WriteLine($"Özet : {successCount}/{results.Count} URL başarılı");
            Console.WriteLine($"Başarısız : {results.Count - successCount} URL başarısız");
            Log("5 dakika bekleniyor...");
            await Task.Delay(TimeSpan.FromMinutes(5));
        }
    }
}