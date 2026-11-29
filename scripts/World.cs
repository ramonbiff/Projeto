using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace TerraViva;

/// <summary>
/// O mundo do jogo. Existe igual no servidor e nos clientes, sempre no caminho /root/Main/World,
/// porque as chamadas de rede (RPC) do Godot procuram o nó pelo mesmo caminho dos dois lados.
///
/// Fluxo da rede:
///   cliente  -> servidor : ServerRegister, ServerInput, ServerGather, ServerCraft (pedidos)
///   servidor -> clientes : ClientSnapshot, ClientResource, ClientStats, ClientMessage (resultados)
///
/// No modo "Hospedar e jogar", o servidor também tem um jogador local (id 1);
/// nesse caso as chamadas para ele mesmo são feitas direto, sem passar pela rede.
/// </summary>
public partial class World : Node3D
{
    private ServerLogic _server;          // só existe no servidor
    private bool _hasLocalPlayer;         // false no servidor dedicado
    private double _snapshotTimer;

    private List<GameData.ResourceDef> _defs;
    private readonly List<Node3D> _resourceNodes = new();
    private int[] _resRemaining;

    private readonly Dictionary<long, Node3D> _avatars = new();
    private readonly Dictionary<long, Vector3> _avatarTargets = new();
    private readonly Dictionary<long, float> _avatarYaw = new();

    private Camera3D _camera;
    private Hud _hud;
    private Vector2 _lastSentMove = new(999, 999);

    private long MyId => Multiplayer.GetUniqueId();

    // ===================== Inicialização =====================

    public void StartServer(bool withLocalPlayer, string localName)
    {
        _server = new ServerLogic(GameData.GenerateResources());
        _server.OnMessage += (id, text) => SendToPeer(id, MethodName.ClientMessage, text);
        _server.OnStatsChanged += id => SendToPeer(id, MethodName.ClientStats, _server.StatsJson(id));
        _server.OnResourceChanged += (res, remaining) => SendToAll(MethodName.ClientResource, res, remaining);

        Multiplayer.PeerDisconnected += OnPeerDisconnected;

        _hasLocalPlayer = withLocalPlayer;
        BuildScene();
        if (withLocalPlayer)
            ServerRegister(localName); // o anfitrião se registra direto
        else
            GD.Print($"[Servidor] Rodando na porta {GameData.Port}. Aguardando jogadores...");
    }

    public void StartClient(string name)
    {
        _hasLocalPlayer = true;
        BuildScene();
        // Assim que conectar, o cliente se apresenta ao servidor.
        Multiplayer.ConnectedToServer += () => SendToServer(MethodName.ServerRegister, name);
    }

    private void BuildScene()
    {
        // Chão
        var ground = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(GameData.WorldSize, GameData.WorldSize) },
            MaterialOverride = Mat(new Color(0.33f, 0.52f, 0.25f)),
        };
        AddChild(ground);

        // Luz e céu
        var sun = new DirectionalLight3D { ShadowEnabled = true };
        sun.RotationDegrees = new Vector3(-55, 35, 0);
        AddChild(sun);
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.55f, 0.75f, 0.95f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.6f, 0.6f, 0.65f),
        };
        AddChild(new WorldEnvironment { Environment = env });

        // Recursos (o mapa é gerado igual em todos pela semente fixa)
        _defs = GameData.GenerateResources();
        _resRemaining = new int[_defs.Count];
        foreach (var d in _defs)
        {
            _resRemaining[d.Id] = d.Max;
            var node = d.Kind == GameData.ResourceKind.Arvore ? MakeTree() : MakeRock();
            node.Position = d.Position;
            AddChild(node);
            _resourceNodes.Add(node);
        }

        if (_hasLocalPlayer)
        {
            _camera = new Camera3D { Current = true };
            AddChild(_camera);
            _camera.Position = new Vector3(0, 12, 10);
            _camera.LookAt(Vector3.Zero);

            _hud = new Hud();
            AddChild(_hud);
            _hud.CraftRequested += recipeId => SendToServer(MethodName.ServerCraft, recipeId);
        }
    }

    // ===================== Loop =====================

    public override void _PhysicsProcess(double delta)
    {
        if (_server != null)
        {
            _server.Tick(delta);
            _snapshotTimer += delta;
            if (_snapshotTimer >= GameData.SnapshotInterval)
            {
                _snapshotTimer = 0;
                BroadcastSnapshot();
            }
        }

        if (_hasLocalPlayer)
            SendLocalInput();
    }

    public override void _Process(double delta)
    {
        // Suaviza o movimento: os avatares deslizam até a última posição enviada pelo servidor.
        float t = 1f - Mathf.Exp(-15f * (float)delta);
        foreach (var (id, avatar) in _avatars)
        {
            avatar.Position = avatar.Position.Lerp(_avatarTargets[id], t);
            avatar.Rotation = new Vector3(0, Mathf.LerpAngle(avatar.Rotation.Y, _avatarYaw[id], t), 0);
        }

        if (_camera != null && _avatars.TryGetValue(MyId, out var me))
        {
            var target = me.Position + new Vector3(0, 12, 10);
            _camera.Position = _camera.Position.Lerp(target, t);
            _camera.LookAt(_camera.Position - new Vector3(0, 12, 10));
        }
    }

    private void SendLocalInput()
    {
        // Não manda nada enquanto digita em algum campo de texto.
        if (GetViewport().GuiGetFocusOwner() is LineEdit) return;
        // Só começa a mandar comandos depois que o servidor criou nosso personagem.
        if (!_avatars.ContainsKey(MyId)) return;

        var move = Vector2.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W)) move.Y -= 1;
        if (Input.IsPhysicalKeyPressed(Key.S)) move.Y += 1;
        if (Input.IsPhysicalKeyPressed(Key.A)) move.X -= 1;
        if (Input.IsPhysicalKeyPressed(Key.D)) move.X += 1;
        if (move != Vector2.Zero) move = move.Normalized();

        // Só envia quando muda, para economizar rede.
        if (move == _lastSentMove) return;
        _lastSentMove = move;
        SendToServer(MethodName.ServerInput, move);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!_hasLocalPlayer) return;
        if (e is InputEventKey { Pressed: true, Echo: false } key && key.PhysicalKeycode == Key.E)
        {
            int res = NearestResource();
            if (res >= 0) SendToServer(MethodName.ServerGather, res);
            else _hud?.AddMessage("Não há nada para coletar por perto.");
        }
    }

    private int NearestResource()
    {
        if (!_avatars.TryGetValue(MyId, out var me)) return -1;
        int best = -1;
        float bestDist = GameData.GatherRange;
        foreach (var d in _defs)
        {
            float dist = me.Position.DistanceTo(d.Position);
            if (dist <= bestDist) { bestDist = dist; best = d.Id; }
        }
        return best;
    }

    // ===================== Servidor: recebe pedidos =====================

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ServerRegister(string name)
    {
        if (!Multiplayer.IsServer()) return;
        long id = Sender();
        if (_server.Players.ContainsKey(id)) return;

        name = string.IsNullOrWhiteSpace(name) ? $"Viajante{id % 1000}" : name.Trim();
        if (name.Length > 16) name = name[..16];

        _server.AddPlayer(id, name);
        GD.Print($"[Servidor] {name} entrou (id {id}). Jogadores: {_server.Players.Count}");

        var remaining = new int[_server.Resources.Count];
        for (int i = 0; i < remaining.Length; i++) remaining[i] = _server.Resources[i].Remaining;
        SendToPeer(id, MethodName.ClientResourceFull, remaining);
        SendToPeer(id, MethodName.ClientStats, _server.StatsJson(id));
        SendToPeer(id, MethodName.ClientMessage, $"Bem-vindo, {name}! WASD anda, E coleta perto de árvores e rochas.");
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void ServerInput(Vector2 move)
    {
        if (!Multiplayer.IsServer()) return;
        _server.SetInput(Sender(), move);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ServerGather(int resourceId)
    {
        if (!Multiplayer.IsServer()) return;
        _server.TryGather(Sender(), resourceId);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ServerCraft(string recipeId)
    {
        if (!Multiplayer.IsServer()) return;
        _server.TryCraft(Sender(), recipeId);
    }

    private void OnPeerDisconnected(long id)
    {
        if (_server.Players.TryGetValue(id, out var p))
            GD.Print($"[Servidor] {p.Name} saiu (id {id}).");
        _server.RemovePlayer(id);
    }

    private void BroadcastSnapshot()
    {
        int n = _server.Players.Count;
        if (n == 0) return;
        var ids = new long[n];
        var pos = new Vector3[n];
        var yaw = new float[n];
        var names = new string[n];
        int i = 0;
        foreach (var p in _server.Players.Values)
        {
            ids[i] = p.Id; pos[i] = p.Position; yaw[i] = p.Yaw; names[i] = p.Name;
            i++;
        }
        SendToAll(MethodName.ClientSnapshot, ids, pos, yaw, names);
    }

    // ===================== Cliente: recebe resultados =====================

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void ClientSnapshot(long[] ids, Vector3[] positions, float[] yaws, string[] names)
    {
        var seen = new HashSet<long>();
        for (int i = 0; i < ids.Length; i++)
        {
            long id = ids[i];
            seen.Add(id);
            if (!_avatars.ContainsKey(id))
            {
                var avatar = MakeAvatar(names[i], id == MyId);
                avatar.Position = positions[i];
                AddChild(avatar);
                _avatars[id] = avatar;
            }
            _avatarTargets[id] = positions[i];
            _avatarYaw[id] = yaws[i];
        }

        // Remove quem saiu do jogo.
        var gone = new List<long>();
        foreach (var id in _avatars.Keys)
            if (!seen.Contains(id)) gone.Add(id);
        foreach (var id in gone)
        {
            _avatars[id].QueueFree();
            _avatars.Remove(id);
            _avatarTargets.Remove(id);
            _avatarYaw.Remove(id);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ClientResourceFull(int[] remaining)
    {
        for (int i = 0; i < remaining.Length && i < _resRemaining.Length; i++)
            ClientResource(i, remaining[i]);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ClientResource(int id, int remaining)
    {
        if (id < 0 || id >= _resRemaining.Length) return;
        _resRemaining[id] = remaining;
        UpdateResourceVisual(id);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ClientStats(string json)
    {
        var stats = JsonSerializer.Deserialize<StatsDto>(json);
        _hud?.SetStats(stats);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ClientMessage(string text)
    {
        _hud?.AddMessage(text);
    }

    // ===================== Ajudantes de rede =====================

    /// <summary>Quem mandou a chamada. Se foi chamada direta (anfitrião), é o próprio id.</summary>
    private long Sender()
    {
        long s = Multiplayer.GetRemoteSenderId();
        return s == 0 ? MyId : s;
    }

    private void SendToServer(StringName method, params Variant[] args)
    {
        if (Multiplayer.IsServer()) Call(method, args);
        else if (Multiplayer.MultiplayerPeer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected)
            RpcId(1, method, args);
    }

    private void SendToPeer(long peer, StringName method, params Variant[] args)
    {
        if (peer == MyId) { if (_hasLocalPlayer) Call(method, args); }
        else RpcId(peer, method, args);
    }

    private void SendToAll(StringName method, params Variant[] args)
    {
        if (Multiplayer.GetPeers().Length > 0) Rpc(method, args);
        if (_hasLocalPlayer) Call(method, args);
    }

    // ===================== Visual =====================

    private static StandardMaterial3D Mat(Color c) => new() { AlbedoColor = c };

    private static Node3D MakeTree()
    {
        var root = new Node3D();
        root.AddChild(new MeshInstance3D
        {
            Name = "Tronco",
            Mesh = new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.3f, Height = 2f },
            Position = new Vector3(0, 1, 0),
            MaterialOverride = Mat(new Color(0.45f, 0.3f, 0.18f)),
        });
        root.AddChild(new MeshInstance3D
        {
            Name = "Copa",
            Mesh = new SphereMesh { Radius = 1.2f, Height = 2.4f },
            Position = new Vector3(0, 2.8f, 0),
            MaterialOverride = Mat(new Color(0.18f, 0.45f, 0.2f)),
        });
        return root;
    }

    private static Node3D MakeRock()
    {
        var root = new Node3D();
        root.AddChild(new MeshInstance3D
        {
            Name = "Pedra",
            Mesh = new SphereMesh { Radius = 0.9f, Height = 1.2f },
            Position = new Vector3(0, 0.4f, 0),
            MaterialOverride = Mat(new Color(0.5f, 0.5f, 0.52f)),
        });
        return root;
    }

    private void UpdateResourceVisual(int id)
    {
        var node = _resourceNodes[id];
        float ratio = (float)_resRemaining[id] / _defs[id].Max;
        if (_defs[id].Kind == GameData.ResourceKind.Arvore)
        {
            // A copa encolhe conforme a árvore é cortada; sem madeira, só fica o toco.
            var crown = node.GetNode<Node3D>("Copa");
            crown.Visible = ratio > 0;
            crown.Scale = Vector3.One * Mathf.Max(0.3f, ratio);
        }
        else
        {
            var rock = node.GetNode<Node3D>("Pedra");
            rock.Scale = Vector3.One * Mathf.Max(0.25f, ratio);
        }
    }

    private static Node3D MakeAvatar(string name, bool isLocal)
    {
        var root = new Node3D();
        var color = isLocal ? new Color(0.25f, 0.45f, 0.9f) : new Color(0.9f, 0.55f, 0.2f);
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.4f, Height = 1.8f },
            Position = new Vector3(0, 0.9f, 0),
            MaterialOverride = Mat(color),
        });
        // "Nariz" para mostrar para onde o personagem está virado.
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.2f, 0.2f, 0.3f) },
            Position = new Vector3(0, 1.4f, 0.45f),
            MaterialOverride = Mat(new Color(0.95f, 0.85f, 0.7f)),
        });
        root.AddChild(new Label3D
        {
            Text = name,
            Position = new Vector3(0, 2.2f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 48,
            OutlineSize = 8,
        });
        return root;
    }
}
