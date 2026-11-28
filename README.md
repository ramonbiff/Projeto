# Terra Viva — protótipo (nome provisório)

Protótipo de um MMO sandbox original: crafting imersivo, combate por habilidade e um mundo simulado.
Este é o **Marco 1**: o esqueleto do jogo com rede.

## O que já funciona

- Menu com **Conectar** e **Hospedar e jogar**.
- **Servidor autoritativo**: o cliente só pede ("quero andar", "quero coletar"); quem decide é o servidor.
- Vários jogadores no mesmo mundo, vendo uns aos outros se mexerem.
- **Coleta**: chegue perto de uma árvore ou rocha e aperte **E** para pegar madeira ou pedra.
- **Habilidades que sobem com o uso** (Lenhador, Mineração, Artesanato), cada vez mais devagar perto de 100.
- **Crafting** com chance de falha e **qualidade** do item baseada na habilidade:
  machado de pedra, picareta de pedra e kit de fogueira. Ferramentas melhoram a coleta.
- **Mundo vivo (bem simples)**: árvores e rochas se recuperam com o tempo.
- Servidor dedicado sem janela (para rodar numa máquina ou VPS).

## Como rodar (passo a passo)

1. Instale o **.NET SDK 8**: https://dotnet.microsoft.com/download/dotnet/8.0
2. Baixe o **Godot 4.5, versão .NET** (a que diz ".NET", não a normal): https://godotengine.org/download
   - Se baixar uma versão mais nova (4.6 etc.), troque a primeira linha do `Projeto.csproj`
     para o mesmo número, por exemplo `Godot.NET.Sdk/4.6.0`.
3. Abra o Godot, clique em **Importar**, escolha a pasta deste projeto e selecione o `project.godot`.
4. Clique no botão **Build** (martelo, canto superior direito) e depois em **Play** (▶ ou F5).

### Testar com 2 jogadores no mesmo PC

1. No Godot, menu **Depurar > Personalizar Instâncias de Execução** (*Debug > Customize Run Instances*).
2. Marque **Ativar Várias Instâncias** e coloque **2**.
3. Aperte Play. Vão abrir duas janelas:
   - na primeira, clique em **Hospedar e jogar**;
   - na segunda, clique em **Conectar** (endereço `127.0.0.1`).

Para jogar com um amigo na mesma rede, use o IP do PC de quem hospeda (porta UDP **7777**).

### Servidor dedicado (sem janela)

No terminal, dentro da pasta do projeto:

```
godot --headless --path . -- --server
```

(`godot` é o caminho do executável do Godot .NET que você baixou.)

## Controles

| Tecla | Ação |
|---|---|
| W A S D | andar |
| E | coletar o recurso mais próximo |
| Botões à direita | fabricar itens |

## Como o código está organizado

| Arquivo | O que faz |
|---|---|
| `scripts/Main.cs` | Menu e início do jogo (cliente, anfitrião ou servidor dedicado) |
| `scripts/World.cs` | Mundo, visual e toda a comunicação de rede |
| `scripts/ServerLogic.cs` | **Regras do jogo** (movimento, coleta, crafting, habilidades). Roda só no servidor |
| `scripts/GameData.cs` | Dados: itens, receitas, recursos, constantes (fácil de ajustar) |
| `scripts/Hud.cs` | Interface na tela |

Dica: para mudar o balanceamento (velocidade, chance de coleta, receitas), comece por `GameData.cs`.

## Próximos passos sugeridos (Marco 2)

1. Salvar personagens e mundo (SQLite primeiro, PostgreSQL depois).
2. Combate direcional com stamina (golpes por direção do mouse, bloqueio, esquiva).
3. Previsão de movimento no cliente (para não sentir atraso em conexões ruins).
4. Construir com o kit de fogueira (colocar objetos no mundo).
5. Mundo mais vivo: animais que pastam, árvores que se espalham, estações do ano.
