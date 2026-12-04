namespace TemizSayfa;

/// <summary>
/// Bir alan adının engellenip engellenmeyeceğine karar verir.
/// Öncelik: kesin engel (DoH vb.) > arkadaş onaylı beyaz liste > site listeleri > anahtar kelimeler.
/// </summary>
public sealed class Blocklist
{
    // Tarayıcıların filtreyi atlamak için kullandığı şifreli DNS adresleri. Bunlar beyaz listeye bile alınamaz.
    static readonly string[] HardBlocked =
    {
        "use-application-dns.net", // Firefox'a "DoH kullanma" sinyali
        "dns.google", "dns.google.com", "cloudflare-dns.com", "one.one.one.one", "1dot1dot1dot1.cloudflare-dns.com",
        "mozilla.cloudflare-dns.com", "chrome.cloudflare-dns.com", "doh.opendns.com", "dns.quad9.net",
        "dns.adguard.com", "dns.adguard-dns.com", "dns.nextdns.io", "doh.cleanbrowsing.org", "doh.dns.sb",
        "dns.mullvad.net", "doh.mullvad.net", "dns.controld.com", "freedns.controld.com", "doh.libredns.gr",
        "dns.alidns.com", "doh.pub", "dns.twnic.tw", "doh.xfinity.com", "dns11.quad9.net", "dns.brahma.world",
    };

    // Bilinen bahis/kumar siteleri (alt alan adları da engellenir).
    static readonly string[] DefaultDomains =
    {
        // Türkiye
        "nesine.com", "bilyoner.com", "misli.com", "iddaa.com", "tuttur.com", "oley.com", "birebin.com",
        "tjk.org", "ekuri.com", "bitalih.com", "millipiyangoonline.com", "sisal.com.tr", "hipodrom.com",
        "onwin.com", "casibom.com", "meritking.com", "bahsegel.com", "youwin.com", "betandyou.com",
        "betano.com", "betano.com.tr", "mostbet.com", "melbet.com", "1win.com", "parimatch.com",
        // Uluslararası
        "bet365.com", "betway.com", "pinnacle.com", "williamhill.com", "unibet.com", "bwin.com",
        "pokerstars.com", "888.com", "888casino.com", "888sport.com", "stake.com", "stake.us", "roobet.com",
        "betfair.com", "paddypower.com", "ladbrokes.com", "coral.co.uk", "skybet.com", "draftkings.com",
        "fanduel.com", "betmgm.com", "22bet.com", "linebet.com", "betwinner.com", "rollbit.com", "bc.game",
        "gamdom.com", "csgoempire.com", "duelbits.com", "shuffle.com", "sportingbet.com", "tipico.com",
        "betsson.com", "leovegas.com", "mrgreen.com", "casumo.com", "partypoker.com", "ggpoker.com",
        "betvictor.com", "boylesports.com", "1xbet.com", "1xslot.com", "melbet.org", "pin-up.casino",
    };

    // Alan adının içinde geçerse engellenen kelimeler (TLD hariç tüm parçalarda aranır).
    static readonly string[] Keywords =
    {
        "bahis", "iddaa", "casino", "kazino", "kumar", "rulet", "roulette", "poker", "jackpot", "slot",
        "blackjack", "baccarat", "bakara", "tombala", "casibom", "onwin", "meritking", "bahsegel", "youwin",
        "parimatch", "1win", "sweetbonanza", "gatesofolympus", "pragmaticplay", "betting", "sportsbook",
    };

    // Bu kelimelerin içindeki "bet"/"slot" vb. geçişleri bahis sayılmaz.
    static readonly string[] Exceptions =
    {
        "alphabet", "alfabet", "better", "between", "betty", "betul", "beta", "tibet", "diabet", "beton",
        "sorbet", "sherbet", "serbet", "bethesda", "bethlehem", "elizabeth", "betray", "nobet", "betik",
        "betim", "mabet", "abbet", "hebet", "timeslot", "slotted", "pokemon",
    };

    static readonly string[] BlockedTlds = { "bet", "casino", "poker", "bingo", "lotto" };

    readonly HashSet<string> hard = new(HardBlocked, StringComparer.Ordinal);
    readonly HashSet<string> defaults = new(DefaultDomains, StringComparer.Ordinal);
    volatile HashSet<string> remote = new(StringComparer.Ordinal);
    volatile WhitelistEntry[] whitelist = Array.Empty<WhitelistEntry>();

    public int RemoteCount => remote.Count;

    public void SetWhitelist(IEnumerable<WhitelistEntry> entries) => whitelist = entries.ToArray();

    public void LoadRemoteFile(string path)
    {
        if (!File.Exists(path)) return;
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == '!') continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var host = parts.Length >= 2 ? parts[1] : parts[0];
            host = Normalize(host);
            if (host.Length > 0 && host.Contains('.') && host != "localhost") set.Add(host);
        }
        remote = set;
    }

    public static string Normalize(string d)
    {
        d = d.Trim().ToLowerInvariant();
        if (d.StartsWith("http://")) d = d[7..];
        if (d.StartsWith("https://")) d = d[8..];
        var cut = d.IndexOfAny(new[] { '/', ':', '?', '#' });
        if (cut >= 0) d = d[..cut];
        return d.TrimEnd('.');
    }

    public bool IsHardBlocked(string domain)
    {
        domain = Normalize(domain);
        return MatchesSuffix(domain, hard);
    }

    public bool IsBlocked(string domain) => Check(domain) != null;

    /// <summary>Engellenme sebebini döndürür; engellenmiyorsa null.</summary>
    public string? Check(string domain)
    {
        domain = Normalize(domain);
        if (domain.Length == 0) return null;
        if (MatchesSuffix(domain, hard)) return "şifreli DNS";
        if (IsWhitelisted(domain)) return null;
        if (MatchesSuffix(domain, defaults)) return "bilinen site";
        if (MatchesSuffix(domain, remote)) return "site listesi";

        var labels = domain.Split('.');
        if (labels.Length >= 2 && Array.IndexOf(BlockedTlds, labels[^1]) >= 0) return "uzantı";
        int end = labels.Length > 1 ? labels.Length - 1 : labels.Length; // TLD'yi atla
        for (int i = 0; i < end; i++)
        {
            var label = labels[i];
            foreach (var kw in Keywords)
                if (ContainsUnexcused(label, kw)) return "anahtar kelime: " + kw;
            if (ContainsUnexcused(label, "bet")) return "anahtar kelime: bet";
        }
        return null;
    }

    bool IsWhitelisted(string domain)
    {
        var now = DateTime.UtcNow;
        foreach (var w in whitelist)
        {
            if (w.UntilUtc is { } until && until < now) continue;
            if (domain == w.Domain || domain.EndsWith("." + w.Domain, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    static bool MatchesSuffix(string domain, HashSet<string> set)
    {
        if (set.Count == 0) return false;
        var d = domain;
        while (true)
        {
            if (set.Contains(d)) return true;
            var dot = d.IndexOf('.');
            if (dot < 0) return false;
            d = d[(dot + 1)..];
        }
    }

    /// <summary>Kelime, istisna bir kelimenin parçası olmayan bir yerde geçiyor mu?</summary>
    static bool ContainsUnexcused(string label, string kw)
    {
        int i = label.IndexOf(kw, StringComparison.Ordinal);
        while (i >= 0)
        {
            bool excused = false;
            foreach (var ex in Exceptions)
            {
                int j = ex.IndexOf(kw, StringComparison.Ordinal);
                while (j >= 0)
                {
                    int start = i - j;
                    if (start >= 0 && start + ex.Length <= label.Length &&
                        string.CompareOrdinal(label, start, ex, 0, ex.Length) == 0) { excused = true; break; }
                    j = ex.IndexOf(kw, j + 1, StringComparison.Ordinal);
                }
                if (excused) break;
            }
            if (!excused) return true;
            i = label.IndexOf(kw, i + 1, StringComparison.Ordinal);
        }
        return false;
    }
}
