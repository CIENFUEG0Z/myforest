using MyForest.Core.Blocking;

namespace MyForest.Core.Tests;

public class BlockingTests
{
    static readonly DateTime T0 = new(2026, 12, 17, 15, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("instagram.com", true)]
    [InlineData("i.instagram.com", true)]
    [InlineData("WWW.Instagram.COM.", true)]
    [InlineData("notinstagram.com", false)]
    [InlineData("instagram.com.evil.net", false)]
    public void Matcher_covers_subdomains_but_not_text_suffixes(string host, bool blocked) =>
        Assert.Equal(blocked, new DomainMatcher(["instagram.com"]).IsBlocked(host));

    [Fact]
    public void Nothing_is_blocked_outside_focus()
    {
        var set = BlockPolicy.Compute(new BlockConfig(), focusActive: false, new HashSet<string>());
        Assert.True(set.IsEmpty);
    }

    [Fact]
    public void Friction_category_opens_only_with_an_active_pass()
    {
        var config = new BlockConfig();
        config.Categorias.Single(c => c.Id == "juegos").Procesos.Add("steam.exe");
        var closed = BlockPolicy.Compute(config, true, new HashSet<string>());
        Assert.True(closed.IsBlockedHost("www.youtube.com"));
        Assert.True(closed.IsBlockedHost("www.instagram.com"));
        Assert.Contains("steam", closed.Processes);

        var open = BlockPolicy.Compute(config, true, new HashSet<string> { "video" });
        Assert.False(open.IsBlockedHost("www.youtube.com"));
        Assert.True(open.IsBlockedHost("www.instagram.com"));
    }

    [Fact]
    public void Allowed_domain_wins_over_a_blocked_parent()
    {
        var config = new BlockConfig
        {
            Categorias =
            [
                new() { Id = "a", Nivel = Level.Blocked, Dominios = ["google.com"] },
                new() { Id = "b", Nivel = Level.Allowed, Dominios = ["docs.google.com"] },
            ],
        };
        var set = BlockPolicy.Compute(config, true, new HashSet<string>());
        Assert.True(set.IsBlockedHost("www.google.com"));
        Assert.False(set.IsBlockedHost("docs.google.com"));
    }

    [Fact]
    public void Pass_flow_requires_reason_wait_and_confirmation()
    {
        var config = new BlockConfig { EsperaSeg = 60, DuracionPaseMin = 10, MotivoMinimo = 20, PasesPorSesion = 2 };
        var passes = new EmergencyPasses();

        Assert.NotNull(passes.Request(config, "redes", "una razón suficientemente larga", T0).error);
        Assert.NotNull(passes.Request(config, "video", "corto", T0).error);

        var (pass, error) = passes.Request(config, "video", "Necesito ver el tutorial del ramo", T0);
        Assert.Null(error);
        Assert.Equal(PassState.Waiting, pass!.State(T0.AddSeconds(30)));
        Assert.NotNull(passes.Confirm(config, pass.Id, T0.AddSeconds(30)));
        Assert.Empty(passes.ActiveCategories(T0.AddSeconds(30)));

        Assert.Equal(PassState.Ready, pass.State(T0.AddSeconds(61)));
        Assert.Null(passes.Confirm(config, pass.Id, T0.AddSeconds(61)));
        Assert.Contains("video", passes.ActiveCategories(T0.AddMinutes(5)));
        Assert.Empty(passes.ActiveCategories(T0.AddSeconds(61).AddMinutes(10)));
    }

    [Fact]
    public void Unconfirmed_pass_expires_and_still_counts()
    {
        var config = new BlockConfig { EsperaSeg = 60, PasesPorSesion = 1, MotivoMinimo = 0 };
        config.Categorias.Add(new() { Id = "otra", Nombre = "Otra", Nivel = Level.Friction });
        var passes = new EmergencyPasses();
        var (pass, _) = passes.Request(config, "video", "x", T0);
        var late = T0.AddSeconds(60) + EmergencyPasses.ConfirmWindow;
        Assert.Equal(PassState.Expired, pass!.State(late));
        Assert.NotNull(passes.Confirm(config, pass.Id, late));
        Assert.NotNull(passes.Request(config, "otra", "y", late).error); // no quedan pases
    }

    [Fact]
    public void Hosts_section_is_added_replaced_and_removed_without_touching_the_rest()
    {
        const string original = "# Copyright\r\n127.0.0.1 localhost\r\n";
        var withBlock = HostsFile.Render(original, ["instagram.com"]);
        Assert.StartsWith("# Copyright\r\n127.0.0.1 localhost\r\n", withBlock);
        Assert.Contains("0.0.0.0 www.instagram.com\r\n", withBlock);
        Assert.Contains(":: instagram.com\r\n", withBlock);

        var replaced = HostsFile.Render(withBlock, ["tiktok.com"]);
        Assert.DoesNotContain("instagram", replaced);
        Assert.Single(replaced.Split(HostsFile.Begin)[1..]);

        Assert.Equal(original, HostsFile.Render(replaced, []));
        Assert.Equal(original, HostsFile.Strip(original));
    }

    [Fact]
    public void Dns_blocked_answer_keeps_id_and_points_to_nowhere()
    {
        var query = DnsMessage.BuildQuery(0xBEEF, "i.instagram.com", DnsMessage.TypeA);
        var q = DnsMessage.ParseQuery(query)!;
        Assert.Equal("i.instagram.com", q.Name);
        Assert.Equal(DnsMessage.TypeA, q.Type);

        var answer = DnsMessage.BlockedResponse(query, q);
        Assert.Equal(0xBE, answer[0]);
        Assert.Equal(0xEF, answer[1]);
        Assert.Equal(0x80, answer[2] & 0x80); // es respuesta
        Assert.Equal(1, answer[7]); // una respuesta
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, answer[^4..]);
        Assert.Equal(query.Length + 16, answer.Length);
    }

    [Fact]
    public void Dns_non_address_queries_get_an_empty_answer()
    {
        var query = DnsMessage.BuildQuery(1, "instagram.com", 65); // HTTPS
        var answer = DnsMessage.BlockedResponse(query, DnsMessage.ParseQuery(query)!);
        Assert.Equal(0, answer[7]);
        Assert.Equal(query.Length, answer.Length);
    }

    [Fact]
    public void Dns_parser_rejects_responses_and_garbage()
    {
        var query = DnsMessage.BuildQuery(1, "example.com", DnsMessage.TypeA);
        query[2] |= 0x80;
        Assert.Null(DnsMessage.ParseQuery(query));
        Assert.Null(DnsMessage.ParseQuery(new byte[5]));
    }

    [Theory]
    [InlineData("100.64.0.1", true)]
    [InlineData("100.101.102.103", true)]
    [InlineData("100.127.255.254", true)]
    [InlineData("100.128.0.1", false)]
    [InlineData("100.63.255.255", false)]
    [InlineData("192.168.1.20", false)]
    public void Tailscale_range_is_100_64_slash_10(string ip, bool tailscale) =>
        Assert.Equal(tailscale, NetAddress.IsTailscale(System.Net.IPAddress.Parse(ip)));

    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.20.1.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("100.101.102.103", false)]
    [InlineData("8.8.8.8", false)]
    public void Private_lan_ranges(string ip, bool lan) =>
        Assert.Equal(lan, NetAddress.IsPrivate(System.Net.IPAddress.Parse(ip)));

    [Theory]
    [InlineData("www.instagram.com", true)]
    [InlineData("i.instagram.com", true)] // la app del celular, historias incluidas
    [InlineData("m.facebook.com", true)]
    [InlineData("asurascans.com", true)]
    [InlineData("www.netflix.com", true)]
    [InlineData("www.disneyplus.com", true)]
    [InlineData("www.primevideo.com", true)]
    [InlineData("play.hbomax.com", true)]
    [InlineData("www.crunchyroll.com", true)]
    [InlineData("www.movistartv.cl", true)]
    [InlineData("m.youtube.com", true)]
    [InlineData("web.whatsapp.com", false)]
    [InlineData("web.telegram.org", false)]
    [InlineData("discord.com", false)]
    [InlineData("www.amazon.com", false)]
    [InlineData("www.movistar.cl", false)]
    public void Default_rules_block_what_was_agreed(string host, bool blocked) =>
        Assert.Equal(blocked, BlockPolicy.Compute(new BlockConfig(), true, new HashSet<string>()).IsBlockedHost(host));

    [Fact]
    public void Default_rules_are_valid()
    {
        var config = new BlockConfig();
        Assert.Null(config.Validate());
        Assert.Contains(config.Categorias, c => c.Nivel == Level.Blocked);
        Assert.Contains(config.Categorias, c => c.Nivel == Level.Friction);
    }
}
