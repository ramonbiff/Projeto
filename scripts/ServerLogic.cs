using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace TerraViva;

/// <summary>Estado de um jogador, guardado apenas no servidor.</summary>
public class PlayerState
{
    public long Id;
    public string Name;
    public Vector3 Position;
    public float Yaw;
    public Vector2 MoveInput;
    public double GatherCooldown;
    public Dictionary<string, int> Inventory = new();
    public Dictionary<string, float> ToolQuality = new(); // melhor qualidade de cada ferramenta (1 a 100)
    public Dictionary<string, float> Skills = new()
    {
        ["lenhador"] = 1f,
        ["mineracao"] = 1f,
        ["artesanato"] = 1f,
    };
}

/// <summary>Estado de um recurso do mundo (árvore ou rocha), guardado no servidor.</summary>
public class ResourceState
{
    public GameData.ResourceDef Def;
    public int Remaining;
    public double RegrowTimer;
}

/// <summary>O que o servidor manda para o dono do personagem: inventário, qualidade e habilidades.</summary>
public class StatsDto
{
    public Dictionary<string, int> Inventory { get; set; } = new();
    public Dictionary<string, float> ToolQuality { get; set; } = new();
    public Dictionary<string, float> Skills { get; set; } = new();
}

/// <summary>
/// Regras do jogo. Roda SÓ no servidor (servidor autoritativo):
/// o cliente apenas pede ("quero andar para cá", "quero coletar aquela árvore")
/// e o servidor decide o que acontece. Isso evita trapaças.
/// Esta classe não depende de nós do Godot, então é fácil de testar e evoluir.
/// </summary>
public class ServerLogic
{
    public readonly Dictionary<long, PlayerState> Players = new();
    public readonly List<ResourceState> Resources = new();

    public event Action<long, string> OnMessage;        // (jogador, texto)
    public event Action<long> OnStatsChanged;            // (jogador)
    public event Action<int, int> OnResourceChanged;     // (recurso, quantidade restante)

    private readonly System.Random _rng = new();

    public ServerLogic(List<GameData.ResourceDef> defs)
    {
        foreach (var d in defs)
            Resources.Add(new ResourceState { Def = d, Remaining = d.Max });
    }

    public PlayerState AddPlayer(long id, string name)
    {
        var p = new PlayerState
        {
            Id = id,
            Name = name,
            Position = new Vector3((float)(_rng.NextDouble() * 4 - 2), 0, (float)(_rng.NextDouble() * 4 - 2)),
        };
        Players[id] = p;
        return p;
    }

    public void RemovePlayer(long id) => Players.Remove(id);

    public void SetInput(long id, Vector2 move)
    {
        if (!Players.TryGetValue(id, out var p)) return;
        if (move.Length() > 1f) move = move.Normalized(); // não deixa o cliente andar mais rápido que o permitido
        p.MoveInput = move;
    }

    public void Tick(double dt)
    {
        float half = GameData.WorldSize / 2f - 0.5f;
        foreach (var p in Players.Values)
        {
            if (p.MoveInput != Vector2.Zero)
            {
                var delta = new Vector3(p.MoveInput.X, 0, p.MoveInput.Y) * GameData.PlayerSpeed * (float)dt;
                var pos = p.Position + delta;
                pos.X = Mathf.Clamp(pos.X, -half, half);
                pos.Z = Mathf.Clamp(pos.Z, -half, half);
                p.Position = pos;
                p.Yaw = Mathf.Atan2(p.MoveInput.X, p.MoveInput.Y);
            }
            if (p.GatherCooldown > 0) p.GatherCooldown -= dt;
        }

        // Mundo vivo (bem simples por enquanto): recursos se recuperam com o tempo.
        foreach (var r in Resources)
        {
            if (r.Remaining >= r.Def.Max) continue;
            r.RegrowTimer += dt;
            if (r.RegrowTimer >= GameData.RegrowInterval)
            {
                r.RegrowTimer = 0;
                r.Remaining++;
                OnResourceChanged?.Invoke(r.Def.Id, r.Remaining);
            }
        }
    }

    public void TryGather(long playerId, int resourceId)
    {
        if (!Players.TryGetValue(playerId, out var p)) return;
        if (resourceId < 0 || resourceId >= Resources.Count) return;
        if (p.GatherCooldown > 0) return;

        var r = Resources[resourceId];
        if (p.Position.DistanceTo(r.Def.Position) > GameData.GatherRange + 0.5f)
        {
            Msg(p, "Muito longe para coletar.");
            return;
        }
        if (r.Remaining <= 0)
        {
            Msg(p, "Não sobrou nada aqui. Volte mais tarde.");
            return;
        }

        p.GatherCooldown = GameData.GatherCooldown;
        bool isTree = r.Def.Kind == GameData.ResourceKind.Arvore;
        string skill = isTree ? "lenhador" : "mineracao";
        string tool = isTree ? "machado" : "picareta";
        string item = isTree ? "madeira" : "pedra";

        float skillValue = p.Skills[skill];
        bool hasTool = p.Inventory.GetValueOrDefault(tool) > 0;
        float toolQuality = hasTool ? p.ToolQuality.GetValueOrDefault(tool, 10f) : 0f;

        // Chance de sucesso cresce com a habilidade e com ferramenta.
        double chance = 0.45 + skillValue / 200.0 + (hasTool ? 0.2 : 0.0);
        if (_rng.NextDouble() > chance)
        {
            GainSkill(p, skill, 0.5f);
            Msg(p, isTree ? "Você bate na árvore, mas não tira nada útil." : "A pedra não cede desta vez.");
            OnStatsChanged?.Invoke(p.Id);
            return;
        }

        // Ferramenta boa pode render uma unidade extra.
        int amount = 1 + (hasTool && _rng.NextDouble() < toolQuality / 100.0 ? 1 : 0);
        amount = Math.Min(amount, r.Remaining);
        r.Remaining -= amount;
        r.RegrowTimer = 0;
        p.Inventory[item] = p.Inventory.GetValueOrDefault(item) + amount;
        GainSkill(p, skill, 1f);

        Msg(p, $"+{amount} {GameData.ItemName(item)}");
        OnResourceChanged?.Invoke(r.Def.Id, r.Remaining);
        OnStatsChanged?.Invoke(p.Id);
    }

    public void TryCraft(long playerId, string recipeId)
    {
        if (!Players.TryGetValue(playerId, out var p)) return;
        var recipe = GameData.FindRecipe(recipeId);
        if (recipe == null) return;

        foreach (var (item, qty) in recipe.Cost)
        {
            if (p.Inventory.GetValueOrDefault(item) < qty)
            {
                Msg(p, $"Faltam materiais: {GameData.DescribeCost(recipe)}.");
                return;
            }
        }

        float skillValue = p.Skills["artesanato"];
        double chance = 0.6 + skillValue / 250.0;
        bool success = _rng.NextDouble() < chance;

        if (!success)
        {
            // Falhar gasta um pouco de material, como em jogos de crafting "duros".
            foreach (var (item, _) in recipe.Cost)
                p.Inventory[item] -= 1;
            GainSkill(p, "artesanato", 0.5f);
            Msg(p, $"Você estragou o trabalho e perdeu um pouco de material.");
            OnStatsChanged?.Invoke(p.Id);
            return;
        }

        foreach (var (item, qty) in recipe.Cost)
            p.Inventory[item] -= qty;

        // Qualidade depende da habilidade, com um pouco de sorte.
        float quality = Mathf.Clamp(10f + skillValue * 0.8f + (float)(_rng.NextDouble() * 20 - 10), 1f, 100f);
        p.Inventory[recipe.Result] = p.Inventory.GetValueOrDefault(recipe.Result) + 1;
        p.ToolQuality[recipe.Result] = Math.Max(p.ToolQuality.GetValueOrDefault(recipe.Result), quality);
        GainSkill(p, "artesanato", 1.5f);

        Msg(p, $"Você criou: {GameData.ItemName(recipe.Result)} (qualidade {quality:0}).");
        OnStatsChanged?.Invoke(p.Id);
    }

    /// <summary>Habilidade sobe com o uso e fica mais lenta perto de 100.</summary>
    private static void GainSkill(PlayerState p, string skill, float factor)
    {
        float s = p.Skills[skill];
        p.Skills[skill] = Math.Min(100f, s + (100f - s) * 0.03f * factor);
    }

    public string StatsJson(long playerId)
    {
        if (!Players.TryGetValue(playerId, out var p)) return "{}";
        return JsonSerializer.Serialize(new StatsDto
        {
            Inventory = p.Inventory,
            ToolQuality = p.ToolQuality,
            Skills = p.Skills,
        });
    }

    private void Msg(PlayerState p, string text) => OnMessage?.Invoke(p.Id, text);
}
