using Godot;
using SmNet;
using SmSim;

namespace SmClient;

// Host rules M1 (decision 2026-12-01-host-rules-match-chooser; protocol 97): the server's Challenge carries the match's host rules; the GameClient applies them to its config
// (GameClient.Rules.cs). The view takes that config once, so its presentation (respawn clock, armour bar, perks, loadout lists) reads the same values the prediction runs.
// The rules never touch the class, weapon or perk lists, so the indices the view built before the Challenge stay valid.
public partial class NetworkView
{
    bool _rulesAdopted;

    /// <summary>Once the client has taken the Challenge's rules: the view plays by <see cref="GameClient.Config"/> (unchanged for the original rules: the same instance).</summary>
    void AdoptServerRules()
    {
        if (_rulesAdopted || _client is not { RulesReceived: true } client) return;
        _rulesAdopted = true;
        if (ReferenceEquals(client.Config, _config)) return;
        _config = client.Config;
        GD.Print($"host rules from the server: {client.Rules.Describe()}; config {_config.Hash():X16}");
    }
}
