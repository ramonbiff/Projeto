using System.Collections.Generic;
using Godot;

namespace TerraViva;

/// <summary>
/// Dados fixos do jogo: constantes, recursos do mundo, itens e receitas.
/// Cliente e servidor usam exatamente os mesmos dados.
/// </summary>
public static class GameData
{
    public const int Port = 7777;
    public const int MaxPlayers = 32;
    public const int WorldSeed = 1234;
    public const float WorldSize = 80f;      // lado do mapa, em metros
    public const float PlayerSpeed = 6f;     // metros por segundo
    public const float GatherRange = 3f;     // distância máxima para coletar
    public const double GatherCooldown = 1.0;
    public const double RegrowInterval = 20.0; // a cada N segundos o recurso recupera 1 unidade
    public const double SnapshotInterval = 0.05; // servidor envia o estado 20x por segundo

    public enum ResourceKind { Arvore, Rocha }

    public record ResourceDef(int Id, ResourceKind Kind, Vector3 Position, int Max);

    /// <summary>
    /// Gera a lista de árvores e rochas. Usa uma semente fixa, então
    /// o servidor e todos os clientes geram o mesmo mapa sem precisar enviá-lo pela rede.
    /// </summary>
    public static List<ResourceDef> GenerateResources()
    {
        var rng = new System.Random(WorldSeed);
        var list = new List<ResourceDef>();
        float half = WorldSize / 2f - 3f;

        Vector3 RandomPos()
        {
            while (true)
            {
                var p = new Vector3((float)(rng.NextDouble() * 2 - 1) * half, 0,
                                    (float)(rng.NextDouble() * 2 - 1) * half);
                if (p.Length() > 6f) return p; // deixa o centro (área de nascimento) livre
            }
        }

        for (int i = 0; i < 45; i++)
            list.Add(new ResourceDef(list.Count, ResourceKind.Arvore, RandomPos(), 5));
        for (int i = 0; i < 25; i++)
            list.Add(new ResourceDef(list.Count, ResourceKind.Rocha, RandomPos(), 8));
        return list;
    }

    // ---------- Itens ----------

    public static readonly Dictionary<string, string> ItemNames = new()
    {
        ["madeira"] = "Madeira",
        ["pedra"] = "Pedra",
        ["machado"] = "Machado de pedra",
        ["picareta"] = "Picareta de pedra",
        ["fogueira"] = "Kit de fogueira",
    };

    public static string ItemName(string id) => ItemNames.TryGetValue(id, out var n) ? n : id;

    // ---------- Habilidades ----------

    public static readonly Dictionary<string, string> SkillNames = new()
    {
        ["lenhador"] = "Lenhador",
        ["mineracao"] = "Mineração",
        ["artesanato"] = "Artesanato",
    };

    public static string SkillName(string id) => SkillNames.TryGetValue(id, out var n) ? n : id;

    // ---------- Receitas ----------

    public record Recipe(string Id, string Result, Dictionary<string, int> Cost);

    public static readonly Recipe[] Recipes =
    {
        new("machado", "machado", new() { ["madeira"] = 3, ["pedra"] = 2 }),
        new("picareta", "picareta", new() { ["madeira"] = 2, ["pedra"] = 3 }),
        new("fogueira", "fogueira", new() { ["madeira"] = 5, ["pedra"] = 3 }),
    };

    public static Recipe FindRecipe(string id)
    {
        foreach (var r in Recipes)
            if (r.Id == id) return r;
        return null;
    }

    public static string DescribeCost(Recipe r)
    {
        var parts = new List<string>();
        foreach (var (item, qty) in r.Cost) parts.Add($"{qty} {ItemName(item)}");
        return string.Join(" + ", parts);
    }
}
