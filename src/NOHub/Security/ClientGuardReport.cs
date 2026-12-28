using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NOHub.ClientGuard
{
    [JsonConverter(typeof(JsonStringEnumConverter<GuardDecision>))]
    public enum GuardDecision
    {
        Allow,
        Warn,
        Block
    }

    [JsonConverter(typeof(JsonStringEnumConverter<AmsiState>))]
    public enum AmsiState
    {
        NotScanned,
        NoDetection,
        MalwareDetected,
        ProviderUnavailable,
        ScanFailed,
        Unknown
    }

    [JsonConverter(typeof(JsonStringEnumConverter<SignatureState>))]
    public enum SignatureState
    {
        UnsignedThirdParty,
        VerifiedOfficial,
        InvalidSignature
    }

    public sealed record GuardFinding(
        [property: JsonPropertyName("capability")] string Capability,
        [property: JsonPropertyName("severity")] string Severity,
        [property: JsonPropertyName("file")] string File,
        [property: JsonPropertyName("detail")] string Detail);

    public sealed class ClientGuardReport
    {
        [JsonPropertyName("engine")]
        public string Engine { get; set; } = "ClientCapabilityGuard/1.0.0 (System.Reflection.Metadata + AMSI)";

        [JsonPropertyName("decision")]
        public GuardDecision Decision { get; set; } = GuardDecision.Allow;

        [JsonPropertyName("signature_state")]
        public SignatureState SignatureState { get; set; } = SignatureState.UnsignedThirdParty;

        [JsonPropertyName("amsi_state")]
        public AmsiState AmsiState { get; set; } = AmsiState.NotScanned;

        [JsonPropertyName("sha256")]
        public string Sha256 { get; set; } = "";

        [JsonPropertyName("size_bytes")]
        public long SizeBytes { get; set; }

        [JsonPropertyName("entries_checked")]
        public int EntriesChecked { get; set; }

        [JsonPropertyName("assemblies_inspected")]
        public int AssembliesInspected { get; set; }

        [JsonPropertyName("capabilities")]
        public List<string> Capabilities { get; set; } = new();

        [JsonPropertyName("findings")]
        public List<GuardFinding> Findings { get; set; } = new();

        public void AddCapability(string cap)
        {
            if (!string.IsNullOrEmpty(cap) && !Capabilities.Contains(cap))
                Capabilities.Add(cap);
        }

        public void AddBlock(string capability, string file, string detail)
        {
            AddCapability(capability);
            Findings.Add(new GuardFinding(capability, "Block", file, detail));
            Decision = GuardDecision.Block;
        }

        public void AddWarn(string capability, string file, string detail)
        {
            AddCapability(capability);
            Findings.Add(new GuardFinding(capability, "Warn", file, detail));
            if (Decision == GuardDecision.Allow)
                Decision = GuardDecision.Warn;
        }

        public string ToJson() => JsonSerializer.Serialize(this, ClientGuardJsonContext.Default.ClientGuardReport);
    }

    public sealed class ClientGuardBatchItem
    {
        [JsonPropertyName("file_name")]
        public string FileName { get; set; } = "";

        [JsonPropertyName("relative_path")]
        public string RelativePath { get; set; } = "";

        [JsonPropertyName("decision")]
        public GuardDecision Decision { get; set; }

        [JsonPropertyName("amsi_state")]
        public AmsiState AmsiState { get; set; }

        [JsonPropertyName("sha256")]
        public string Sha256 { get; set; } = "";

        [JsonPropertyName("size_bytes")]
        public long SizeBytes { get; set; }

        [JsonPropertyName("entries_checked")]
        public int EntriesChecked { get; set; }

        [JsonPropertyName("assemblies_inspected")]
        public int AssembliesInspected { get; set; }

        [JsonPropertyName("elapsed_ms")]
        public long ElapsedMs { get; set; }

        [JsonPropertyName("capabilities")]
        public List<string> Capabilities { get; set; } = new();

        [JsonPropertyName("findings")]
        public List<GuardFinding> Findings { get; set; } = new();
    }

    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(ClientGuardReport))]
    [JsonSerializable(typeof(List<ClientGuardBatchItem>))]
    public partial class ClientGuardJsonContext : JsonSerializerContext
    {
    }
}
