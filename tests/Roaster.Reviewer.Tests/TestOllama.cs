/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using Roaster.Reviewer.Options;

namespace Roaster.Reviewer.Tests;

internal static class TestOllama
{
    public static readonly OllamaOptions Options = new() { Endpoint = "http://ollama:11434", ModelId = "test-model:1b" };
}
