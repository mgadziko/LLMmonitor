using System.Text.Json;
using LLMmonitor.Windows;

var passed = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException($"FAIL: {name}");
    Console.WriteLine($"PASS: {name}");
    passed++;
}

using (var ollama = JsonDocument.Parse("""{"models":[{"name":"qwen4:latest","size":1000}]}"""))
{
    var parsed = MonitorService.ParseOllama(ollama.RootElement);
    Check(parsed.Count == 1 && parsed[0].Name == "qwen4:latest" && parsed[0].SizeBytes == 1000, "Ollama inventory parsing");
}

using (var openAI = JsonDocument.Parse("""{"data":[{"id":"qwen4-alias"}]}"""))
{
    var parsed = MonitorService.ParseOpenAI(openAI.RootElement);
    using var props = JsonDocument.Parse("""{"model_alias":"qwen4-alias","model_path":"C:\\models\\Qwen4-35B-Q4_K_M-00001-of-00003.gguf"}""");
    MonitorService.ResolveLoadedGGUF(parsed, props.RootElement);
    Check(parsed.Count == 1 && parsed[0].Name == "Qwen4-35B-Q4_K_M" && parsed[0].ApiAlias == "qwen4-alias", "llama-server GGUF name and alias parsing");
}

using (var lmStudio = JsonDocument.Parse("""{"data":[{"id":"model-x","max_context_length":65536}]}"""))
{
    var parsed = MonitorService.ParseLMStudio(lmStudio.RootElement);
    Check(parsed.Count == 1 && parsed[0].ContextLength == 65536, "LM Studio inventory parsing");
}

var hardware = MonitorService.ParseNvidiaSmi("""
0, NVIDIA GeForce RTX 3090, 24576, 12288, 46, 12, 180.25, 610.88
1, NVIDIA GeForce RTX 3090, 24576, 12288, 47, 15, 181.50, 610.88
""");
Check(hardware.Gpus.Count == 2 && hardware.Gpus[0].Temperature == "46 °C" && hardware.DriverVersion == "610.88", "NVIDIA telemetry parsing");

Console.WriteLine($"All {passed} Windows monitor smoke tests passed.");
