// One image, two modes: the Worker (default) and `job smoke-test`.
if (args is ["job", "smoke-test"])
{
    foreach (var (key, value) in Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
                 .Select(e => ((string)e.Key, (string?)e.Value)).Where(e => e.Item1.StartsWith("services__", StringComparison.Ordinal) || e.Item1.StartsWith("API_", StringComparison.Ordinal)))
    {
        Console.WriteLine($"S16 {key}={value}");
    }

    var baseUrl = Environment.GetEnvironmentVariable("services__api__https__0") ?? Environment.GetEnvironmentVariable("services__api__http__0")
        ?? throw new InvalidOperationException("No API endpoint.");
    using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(30) };
    var ok = true;
    foreach (var (path, expected) in new[] { ("/health/ready", 200), ("/v1/orders", 401), ("/", 200) })
    {
        try
        {
            using var response = await http.GetAsync(path);
            var body = await response.Content.ReadAsStringAsync();
            Console.WriteLine($"S16 GET {baseUrl}{path} -> {(int)response.StatusCode} (expected {expected}) {body[..Math.Min(body.Length, 200)]}");
            ok &= (int)response.StatusCode == expected;
        }
        catch (Exception exception)
        {
            Console.WriteLine($"S16 GET {path} failed: {exception.GetType().Name}: {exception.Message}");
            ok = false;
        }
    }

    Console.WriteLine($"S16 smoke-test {(ok ? "passed" : "FAILED")}");
    return ok ? 0 : 1;
}

Console.WriteLine("S16 worker running");
await Task.Delay(Timeout.Infinite);
return 0;
