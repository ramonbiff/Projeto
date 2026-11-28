using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace TerraViva;

/// <summary>
/// Interface na tela: inventário, habilidades, botões de crafting e mensagens.
/// Montada por código para ficar fácil de ler e mudar.
/// </summary>
public partial class Hud : CanvasLayer
{
    public event Action<string> CraftRequested;

    private Label _stats;
    private Label _log;
    private readonly List<string> _messages = new();

    public override void _Ready()
    {
        _stats = new Label { Position = new Vector2(12, 12) };
        AddStyle(_stats);
        AddChild(_stats);

        _log = new Label
        {
            AnchorTop = 1, AnchorBottom = 1,
            OffsetTop = -190, OffsetLeft = 12, OffsetRight = 700,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        AddStyle(_log);
        AddChild(_log);

        // Painel de crafting no canto direito
        var panel = new PanelContainer
        {
            AnchorLeft = 1, AnchorRight = 1,
            OffsetLeft = -300, OffsetTop = 12, OffsetRight = -12,
        };
        var box = new VBoxContainer();
        panel.AddChild(box);
        box.AddChild(new Label { Text = "Crafting" });
        foreach (var r in GameData.Recipes)
        {
            var b = new Button { Text = $"{GameData.ItemName(r.Result)}\n{GameData.DescribeCost(r)}" };
            string id = r.Id;
            b.Pressed += () => CraftRequested?.Invoke(id);
            b.FocusMode = Control.FocusModeEnum.None; // não "rouba" o teclado do jogo
            box.AddChild(b);
        }
        box.AddChild(new Label
        {
            Text = "WASD: andar\nE: coletar (perto de árvore/rocha)\nFerramentas melhoram a coleta.",
        });
        AddChild(panel);

        SetStats(new StatsDto());
    }

    public void SetStats(StatsDto s)
    {
        var lines = new List<string> { "Inventário:" };
        var items = s.Inventory.Where(kv => kv.Value > 0).ToList();
        if (items.Count == 0) lines.Add("  (vazio)");
        foreach (var (id, qty) in items)
        {
            string q = s.ToolQuality.TryGetValue(id, out var ql) ? $"  [qualidade {ql:0}]" : "";
            lines.Add($"  {GameData.ItemName(id)}: {qty}{q}");
        }
        lines.Add("");
        lines.Add("Habilidades:");
        foreach (var (id, val) in s.Skills)
            lines.Add($"  {GameData.SkillName(id)}: {val:0.00}");
        _stats.Text = string.Join("\n", lines);
    }

    public void AddMessage(string text)
    {
        _messages.Add(text);
        if (_messages.Count > 8) _messages.RemoveAt(0);
        _log.Text = string.Join("\n", _messages);
    }

    private static void AddStyle(Label l)
    {
        l.AddThemeColorOverride("font_outline_color", Colors.Black);
        l.AddThemeConstantOverride("outline_size", 6);
    }
}
