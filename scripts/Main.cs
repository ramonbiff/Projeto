using System.Linq;
using Godot;

namespace TerraViva;

/// <summary>
/// Ponto de entrada. Mostra o menu (Conectar / Hospedar) ou, se o jogo foi iniciado
/// com "--server", sobe direto um servidor dedicado sem janela.
/// </summary>
public partial class Main : Node
{
    private CanvasLayer _menu;
    private LineEdit _nameEdit;
    private LineEdit _addressEdit;
    private Label _status;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs());
        if (args.Contains("--server"))
        {
            StartDedicatedServer();
            return;
        }
        BuildMenu();
    }

    private void StartDedicatedServer()
    {
        var peer = new ENetMultiplayerPeer();
        var err = peer.CreateServer(GameData.Port, GameData.MaxPlayers);
        if (err != Error.Ok)
        {
            GD.PrintErr($"[Servidor] Não consegui abrir a porta {GameData.Port}: {err}");
            GetTree().Quit(1);
            return;
        }
        Multiplayer.MultiplayerPeer = peer;
        CreateWorld().StartServer(withLocalPlayer: false, localName: null);
    }

    private void Host()
    {
        var peer = new ENetMultiplayerPeer();
        var err = peer.CreateServer(GameData.Port, GameData.MaxPlayers);
        if (err != Error.Ok)
        {
            _status.Text = $"Não consegui abrir a porta {GameData.Port} ({err}). Já tem um servidor rodando?";
            return;
        }
        Multiplayer.MultiplayerPeer = peer;
        _menu.QueueFree();
        CreateWorld().StartServer(withLocalPlayer: true, localName: _nameEdit.Text);
    }

    private void Join()
    {
        string address = string.IsNullOrWhiteSpace(_addressEdit.Text) ? "127.0.0.1" : _addressEdit.Text.Trim();
        var peer = new ENetMultiplayerPeer();
        var err = peer.CreateClient(address, GameData.Port);
        if (err != Error.Ok)
        {
            _status.Text = $"Erro ao conectar: {err}";
            return;
        }
        Multiplayer.MultiplayerPeer = peer;
        Multiplayer.ConnectionFailed += () => BackToMenu("Não foi possível conectar ao servidor.");
        Multiplayer.ServerDisconnected += () => BackToMenu("A conexão com o servidor caiu.");
        _menu.QueueFree();
        CreateWorld().StartClient(_nameEdit.Text);
    }

    private World CreateWorld()
    {
        // O nome "World" é importante: o caminho do nó tem que ser igual no servidor e no cliente.
        var world = new World { Name = "World" };
        AddChild(world);
        return world;
    }

    private void BackToMenu(string reason)
    {
        GD.Print(reason);
        var tree = GetTree();
        Callable.From(() =>
        {
            tree.GetMultiplayer().MultiplayerPeer?.Close();
            // Troca por uma API de rede nova, para não sobrar nenhum evento ligado ao mundo antigo.
            tree.SetMultiplayer(MultiplayerApi.CreateDefaultInterface());
            tree.ReloadCurrentScene();
        }).CallDeferred();
    }

    private void BuildMenu()
    {
        _menu = new CanvasLayer();
        AddChild(_menu);

        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _menu.AddChild(center);

        var box = new VBoxContainer { CustomMinimumSize = new Vector2(360, 0) };
        center.AddChild(box);

        box.AddChild(new Label
        {
            Text = "Terra Viva — protótipo",
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        box.AddChild(new Label { Text = "Seu nome:" });
        _nameEdit = new LineEdit { Text = "Viajante", MaxLength = 16 };
        box.AddChild(_nameEdit);

        box.AddChild(new Label { Text = "Endereço do servidor:" });
        _addressEdit = new LineEdit { Text = "127.0.0.1" };
        box.AddChild(_addressEdit);

        var join = new Button { Text = "Conectar" };
        join.Pressed += Join;
        box.AddChild(join);

        var host = new Button { Text = "Hospedar e jogar" };
        host.Pressed += Host;
        box.AddChild(host);

        _status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(_status);
    }
}
