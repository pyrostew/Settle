using System.Text.Json.Serialization;

namespace ReceiptSplitter.Core;

/// <summary>Source-generated JSON metadata so serialization is trim-safe in WebAssembly.</summary>
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(Bill))]
public sealed partial class BillJsonContext : JsonSerializerContext;
