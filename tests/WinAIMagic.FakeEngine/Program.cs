using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

// A stand-in for llama-server, the serve layer and ggml-rpc-server. Understands:
//   --port P            serves /health, /slots, /metrics and /v1/chat/completions on 127.0.0.1:P
//   --parent-pipe       stops (exit 0) when stdin ends, as the serve layer does
//   --marker FILE       appends how it was stopped ("break" or "pipe") and its environment key to FILE
//   --spawn-child       starts a copy of itself with --sleep, and prints "child <pid>"
//   --sleep             does nothing until killed
//   --exit N            prints an error and exits with code N at once
//   --ignore-break      a break does not stop it
//   --delay-health MS   /health answers 503 for this long
//   --idle              /slots says that nothing is being worked on
//   --break-gpu MS      says, this long after the app saw it was up, that its GPU backend is lost
//   --print-name        prints lines with the upstream project's name in them, as a real engine does

string Arg(string name, string fallback = "")
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}
bool Has(string name) => args.Contains(name);

if (Has("--version"))
{
    Console.WriteLine("version: 1234 (fake)");
    return 0;
}
if (Has("--exit"))
{
    Console.WriteLine("error: loading the model failed");
    return int.Parse(Arg("--exit"));
}
if (Has("--sleep"))
{
    Thread.Sleep(Timeout.Infinite);
    return 0;
}

// The image engine: prints its stages like the real one and writes a PNG. The prompt decides what happens.
if (Has("--diffusion-model"))
{
    string prompt = Arg("-p");
    Console.WriteLine("[I] total params memory size = 5020.00MB --- x.cpp:1");
    Console.WriteLine("  |##################                                | 107/298 -   2.45GB/s");
    Console.WriteLine("[I] get_learned_condition completed, taking 0.10s --- image.cpp:627");
    if (prompt == "kapot" || (prompt == "kaart stuk" && !Has("--backend")))
    {
        Console.WriteLine("[E] sampling for image 1/1 failed after 0.60s --- image.cpp:1008");
        return 3;
    }
    Console.WriteLine("[I] sampling using Euler method --- request.cpp:477");
    Console.Out.Flush();
    if (prompt == "slaap") Thread.Sleep(Timeout.Infinite);
    for (int step = 1; step <= 4; step++) Console.Write($"\r  |=====>    | {step}/4 -   4.48it/s\u001b[K");
    Console.WriteLine();
    Console.WriteLine("[I] sampling completed, taking 1.66s --- image.cpp:1000");
    Console.WriteLine("[I] decode_first_stage completed, taking 0.54s --- image.cpp:722");
    if (prompt != "geen bestand") File.WriteAllBytes(Arg("-o"), new byte[] { 0x89, 0x50, 0x4E, 0x47 });
    return 0;
}

// The speech engine: writes what it "heard" into <-of>.txt. The model file holds what happens: "kapot" always fails, "kaart stuk"
// fails on the card; else the text says the language, where it ran and how many samples the WAV held.
// With -oj it writes words with times into <-of>.json, as for a recorded conversation.
if (Has("-oj"))
{
    string how = File.Exists(Arg("-m")) ? File.ReadAllText(Arg("-m")).Trim() : "";
    if (how == "kapot" || (how == "kaart stuk" && !Has("-ng")))
    {
        Console.WriteLine("whisper_init: failed to allocate memory, error 2");
        return 1;
    }
    if (how == "traag") Thread.Sleep(60_000);
    Console.WriteLine("whisper_print_progress_callback: progress =  50%");
    Console.WriteLine("[00:00:00.000 --> 00:00:01.000]  geheim gezegd failed");
    string[] words = [" [muziek]", " Goedemorgen", " (zachte", " muziek)", " allemaal.", " " + Arg("-l"), Has("-ng") ? " processor" : " kaart", Has("--vad") ? " stil" : " alles"];
    File.WriteAllText(Arg("-of") + ".json", "{\"transcription\":[" + string.Join(",", words.Select((w, i) => $"{{\"offsets\":{{\"from\":{i * 400},\"to\":{i * 400 + 350}}},\"text\":\"{w}\"}}")) + "]}", new UTF8Encoding(false));
    return 0;
}

if (Has("-otxt"))
{
    string how = File.Exists(Arg("-m")) ? File.ReadAllText(Arg("-m")).Trim() : "";
    if (how == "kapot" || (how == "kaart stuk" && !Has("-ng")))
    {
        Console.WriteLine("whisper_init: failed to allocate memory, error 2");
        return 1;
    }
    long samples = (new FileInfo(Arg("-f")).Length - 44) / 2;
    File.WriteAllText(Arg("-of") + ".txt", how == "stil" ? "[BLANK_AUDIO]\n" : $" [muziek]\n hallo in {Arg("-l")}\n op de {(Has("-ng") ? "processor" : "kaart")}, {samples} samples\n", new UTF8Encoding(false));
    return 0;
}

string marker = Arg("--marker");
void Mark(string how)
{
    if (marker.Length == 0) return;
    File.AppendAllText(marker, how + " key=" + Environment.GetEnvironmentVariable("LLAMA_API_KEY") + "\n");
}

var stop = new TaskCompletionSource<int>();
if (!Has("--ignore-break"))
{
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        Mark("break");
        stop.TrySetResult(0);
    };
}
if (Has("--parent-pipe"))
{
    new Thread(() =>
    {
        var s = Console.OpenStandardInput();
        var b = new byte[4096];
        try { while (s.Read(b, 0, b.Length) > 0) { } } catch (IOException) { }
        Mark("pipe");
        stop.TrySetResult(0);
    }) { IsBackground = true }.Start();
}
if (Has("--spawn-child"))
{
    var self = Environment.ProcessPath!;
    var child = Process.Start(new ProcessStartInfo(self, "--sleep") { UseShellExecute = false, CreateNoWindow = true })!;
    Console.WriteLine("child " + child.Id);
}
if (Has("--print-name"))
{
    Console.WriteLine("[Maya] loading general.name = GLM-5.3-Flash-MAYA-S24");
    Console.WriteLine("llama_model_loader: - kv general.name str = maya");
}
Console.WriteLine("load_tensors: loading");
Console.Out.Flush();

int port = int.Parse(Arg("--port", "0"));
int delay = int.Parse(Arg("--delay-health", "0"));
var clock = Stopwatch.StartNew();
var seen = new TaskCompletionSource();
if (port > 0)
{
    var listener = new TcpListener(IPAddress.Loopback, port);
    listener.Start();
    if (Has("--break-gpu"))
        _ = Task.Run(async () =>
        {
            await seen.Task;
            await Task.Delay(int.Parse(Arg("--break-gpu")));
            Console.WriteLine("E graph_compute: backend is in error state from a previous command buffer failure");
            Console.Out.Flush();
        });
    _ = Task.Run(async () =>
    {
        int decoded = 0;
        while (true)
        {
            var client = await listener.AcceptTcpClientAsync();
            _ = Task.Run(() =>
            {
                using (client)
                {
                    var stream = client.GetStream();
                    var buffer = new byte[65536];
                    int n = stream.Read(buffer, 0, buffer.Length);
                    var head = Encoding.UTF8.GetString(buffer, 0, Math.Max(n, 0));
                    var path = head.Split(' ').ElementAtOrDefault(1) ?? "/";
                    int status = 200;
                    string body = "{}";
                    if (path == "/health") { if (clock.ElapsedMilliseconds < delay) status = 503; else { body = "{\"status\":\"ok\"}"; seen.TrySetResult(); } }
                    else if (path == "/slots") body = "[{\"id\":0,\"is_processing\":" + (Has("--idle") ? "false" : "true") + ",\"next_token\":[{\"n_decoded\":" + Interlocked.Add(ref decoded, 10) + "}]}]";
                    else if (path == "/metrics") body = "{\"live\":{\"state\":\"generating\",\"tok_s\":12.5},\"tiers\":{\"now\":{\"vram_hit\":0.8}},\"hardware\":{\"gpu\":{\"temp\":61}}}";
                    else if (path.StartsWith("/v1/chat/completions"))
                    {
                        // the rest of a body that did not arrive with the headers
                        int expected = int.TryParse(head.Split('\n').FirstOrDefault(l => l.StartsWith("Content-Length", StringComparison.OrdinalIgnoreCase))?.Split(':')[1].Trim(), out var cl) ? cl : 0;
                        int have = n - head.IndexOf("\r\n\r\n", StringComparison.Ordinal) - 4;
                        while (have < expected) { int m = stream.Read(buffer, 0, buffer.Length); if (m <= 0) break; have += m; }
                        body = "{\"choices\":[{\"message\":{\"content\":\"ok\"}}],\"timings\":{\"prompt_per_second\":100.5,\"prompt_n\":2500,\"predicted_per_second\":20.25,\"predicted_n\":300}}";
                    }
                    var response = $"HTTP/1.1 {status} X\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
                    stream.Write(Encoding.UTF8.GetBytes(response));
                }
            });
        }
    });
}
return await stop.Task;
