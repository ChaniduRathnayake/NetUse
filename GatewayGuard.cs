using System;
using System.Collections.Generic;
using System.Linq;

namespace NetUse;

/// <summary>A network-card address seen as a network's gateway. Trusted = normal for that network.</summary>
public sealed record GatewayRow(string Mac, bool Trusted, long FirstSeen, long LastSeen);

public interface IGatewayStore
{
    List<GatewayRow> GetGateways(string network);
    void SaveGateway(string network, GatewayRow row);
}

/// <summary>One connected adapter: the network it's on, and what identifies this connection to it.</summary>
public sealed record GatewayLink(string AdapterId, string Network, string Connection);

/// <summary>Spoofing: the gateway's address moved to another device while connected. Otherwise it was different on connecting.</summary>
public sealed record GatewayEvent(bool Spoofing, string Mac, string Previous);

/// <summary>
/// ARP spoofing detection. To read a PC's traffic, a device on the same network claims to be the router, so the router's
/// IP address suddenly belongs to another network card. This class only holds the rules (no Windows calls):
///   - a network's first gateway address is learned silently;
///   - a change while connected is an alert, and the new address stays untrusted;
///   - a change noticed on connecting is a milder notice, and the new address is trusted: usually it's a new router, or
///     another network that uses the same addresses (many routers are 192.168.1.1);
///   - an untrusted address becomes trusted after a day in which the old one was never seen (the router was replaced).
/// An attack that was already running when NetUse first saw a network can't be noticed this way.
/// Not thread-safe, except <see cref="Disconnected"/>.
/// </summary>
public sealed class GatewayGuard
{
    public const long TrustAfter = 24 * 3600, RepeatAfter = 600, TouchEvery = 600, MaxGap = 30;
    public const int MaxUntrusted = 20; // per network: a device inventing addresses can't fill the database

    private sealed class Session
    {
        public string Connection = "", Mac = "";
        public bool Settled, Trusted;
        public long Seen, Touched;
    }

    private readonly IGatewayStore _store;
    private readonly Dictionary<string, Session> _sessions = new();
    private readonly Dictionary<string, long> _alerted = new();
    private readonly HashSet<string> _dropped = new();

    public GatewayGuard(IGatewayStore store) => _store = store;

    /// <summary>The adapter lost its connection, so it may be on another network next time.</summary>
    public void Disconnected(string adapterId) { lock (_dropped) _dropped.Add(adapterId); }

    /// <summary>
    /// Called every few seconds with the gateway's current address (null: Windows hasn't talked to it lately).
    /// Returns something to report, or null.
    /// </summary>
    public GatewayEvent? Observe(GatewayLink link, string? mac, long now)
    {
        bool dropped;
        lock (_dropped) dropped = _dropped.Remove(link.AdapterId);
        string connection = link.Network + "\n" + link.Connection;
        if (dropped || !_sessions.TryGetValue(link.AdapterId, out var s) || s.Connection != connection || now - s.Seen > MaxGap || now < s.Seen)
        {
            // Just connected: look again next time, when Windows' tables certainly describe this network
            _sessions[link.AdapterId] = new Session { Connection = connection, Seen = now };
            return null;
        }
        s.Seen = now;
        if (mac == null) return null;
        bool connecting = !s.Settled, changed = connecting || s.Mac != mac;
        if (!changed && now - s.Touched < TouchEvery) return null;

        s.Settled = true; s.Mac = mac; s.Touched = now;
        var rows = _store.GetGateways(link.Network);
        var row = rows.FirstOrDefault(r => r.Mac == mac);
        var usual = rows.Where(r => r.Trusted).OrderByDescending(r => r.LastSeen).FirstOrDefault();

        if (usual == null || row is { Trusted: true } || (!changed && s.Trusted)) // (the last: the history was just cleared)
            return Trust(link, s, row, mac, now);

        if (row == null && connecting)
        {
            Trust(link, s, null, mac, now);
            // phone hotspots invent a new private address every time
            return DeviceScanner.IsRandomMac(mac) && DeviceScanner.IsRandomMac(usual.Mac) ? null : new GatewayEvent(false, mac, usual.Mac);
        }

        if (row != null && now - row.FirstSeen >= TrustAfter && usual.LastSeen < row.FirstSeen)
            return Trust(link, s, row, mac, now);

        s.Trusted = false;
        if (row != null) _store.SaveGateway(link.Network, row with { LastSeen = now });
        else if (rows.Count(r => !r.Trusted) < MaxUntrusted) _store.SaveGateway(link.Network, new GatewayRow(mac, false, now, now));
        if (!changed || (_alerted.TryGetValue(link.Network, out long last) && now - last < RepeatAfter)) return null;
        _alerted[link.Network] = now;
        return new GatewayEvent(true, mac, usual.Mac);
    }

    private GatewayEvent? Trust(GatewayLink link, Session s, GatewayRow? row, string mac, long now)
    {
        s.Trusted = true;
        _store.SaveGateway(link.Network, new GatewayRow(mac, true, row?.FirstSeen ?? now, now));
        return null;
    }
}
