using Godot;
using SmNet;
using SmSim;

namespace SmClient;

// Host rules M1 (decision 2026-12-01-host-rules-match-chooser; protocol 96): the server's Challenge carries the match's host rules; the GameClient applies them to its config
// (GameClient.Rules.cs). The view takes that config once, so its presentation (respawn clock, armour bar, perks, loadout lists) reads the same values the prediction runs.
// The rules never touch the class, weapon or perk lists, so the indices the view built before the Challenge stay valid.
public partial class NetworkView
{
    /// <summary>The client config last adopted (review F5: a reference, not a flag, so a new connection's or a new Challenge's config is taken again; added content that later swaps the view's own config, e.g. Warfront's Chaos table, is not undone while the client's stays the same).</summary>
    SimConfig? _adoptedClientConfig;

    /// <summary>Whenever the client has taken a Challenge's rules into a config not yet adopted: the view plays by <see cref="GameClient.Config"/> (the same instance for the original rules).</summary>
    void AdoptServerRules()
    {
        if (_client is not { RulesReceived: true } client || ReferenceEquals(client.Config, _adoptedClientConfig)) return;
        _adoptedClientConfig = client.Config;
        if (ReferenceEquals(client.Config, _config)) return;
        _config = client.Config;
        GD.Print($"host rules from the server: {client.Rules.Describe()}; config {_config.Hash():X16}");
    }
}
