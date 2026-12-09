/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
namespace Roaster.Reviewer.Options;

public sealed class OllamaOptions
{
    public required string Endpoint { get; init; }  // e.g. "http://ollama:11434"
    public required string ModelId  { get; init; }  // e.g. "deepseek-coder:6.7b"

    public double Temperature      { get; init; } = 0.2;   // low: grounded findings (minimises invented issues), a little room for the roast
    public int?   MaxOutputTokens  { get; init; }          // null = uncapped (avoids truncating the JSON response)
    public int    ContextLength    { get; init; } = 8192;  // num_ctx; Ollama silently drops input that doesn't fit
}
