using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace EditorHelper2.Features.Spawns;

internal sealed class SpawnCategoryStore(string mapPath, string table, string tier)
{
    private readonly string _path = Path.Combine(mapPath, "EditorHelper2", "SpawnCategories.txt");
    private readonly string _key = Uri.EscapeDataString(table) + "/" + Uri.EscapeDataString(tier) + "=";

    public string Load() => File.Exists(_path)
        ? File.ReadLines(_path).FirstOrDefault(line => line.StartsWith(_key, StringComparison.Ordinal))?.Substring(_key.Length) ?? ""
        : "";

    public void Save(string category)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        List<string> lines = File.Exists(_path)
            ? File.ReadLines(_path).Where(line => !line.StartsWith(_key, StringComparison.Ordinal)).ToList()
            : new();
        if (category != "") lines.Add(_key + category);
        File.WriteAllLines(_path, lines);
    }
}
