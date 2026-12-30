using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NOHub.Models;
using Steamworks;

namespace NOHub.Services
{
    public sealed class DiscoveredServer
    {
        public string Name { get; set; } = "";
        public string CleanName { get; set; } = "";
        public bool IsLobby { get; set; }
        public string Ip { get; set; } = "";
        public int GamePort { get; set; }
        public int QueryPort { get; set; }
        public ulong SteamId { get; set; }
        public ulong LobbyId { get; set; }
        public string HostAddress { get; set; } = "";
        public int Players { get; set; }
        public int MaxPlayers { get; set; }
        public int PingMs { get; set; }
        public bool HasPassword { get; set; }
        public bool IsModded { get; set; }
        public string GameVersion { get; set; } = "";
        public string MapName { get; set; } = "";
        public string MissionName { get; set; } = "";
        public string Description { get; set; } = "";
        public string ModlistUrl { get; set; } = "";
        public string Mode { get; set; } = "";
        public string Region { get; set; } = "";
        public string StartTime { get; set; } = "";
        public Dictionary<string, string> Rules { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class SteamFriendInfo
    {
        public ulong SteamId { get; set; }
        public string Name { get; set; } = "";
        public bool IsOnline { get; set; }
        public bool IsPlayingNuclearOption { get; set; }
        public uint PlayingAppId { get; set; }
        public ulong LobbyId { get; set; }
        public string ServerIp { get; set; } = "";
        public int ServerPort { get; set; }
        public string RichPresence { get; set; } = "";
    }

    public sealed class ServerQueryResult
    {
        public List<DiscoveredServer> Servers { get; set; } = new();
        public List<SteamFriendInfo> Friends { get; set; } = new();
        public string Error { get; set; } = "";
    }

    public enum ServerModStatus
    {
        Installed,
        Missing,
        VersionMismatch,
        NotInCatalog
    }

    public sealed class ServerModEntry
    {
        public string ModId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string RequiredVersion { get; set; } = "";
        public string InstalledVersion { get; set; } = "";
        public string Author { get; set; } = "";
        public string Description { get; set; } = "";
        public ServerModStatus Status { get; set; }
        public MergedModRecord CatalogRecord { get; set; }
    }

    public sealed class NommPackageRef
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("version")]
        public string Version { get; set; } = "";
    }

    public static class ServerBrowserService
    {
        private const uint NuclearOptionAppId = 2168680;
        private const string NosmrDownloadUrl = "https://github.com/RaylaValdez/NOSMR/releases/download/v1.2.5/NOSMR.dll";
        private const string VanillaHoldSuffix = ".nohub-vanilla-hold";
        private static readonly Regex NommUrlRegex = new(@"\[nomm:(https://[^\s\]]+)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex RichTextRegex = new(@"<[^>]+>", RegexOptions.Compiled);
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = false
        };

        /// <summary>
        /// Runs inside a short-lived hidden child process (NOHub.exe --steam-query)
        /// so SteamAPI.Init / Shutdown never collides with the main WPF app or running game.
        /// </summary>
        public static void RunSteamQueryWorker(string gameDir, string outJsonPath)
        {
            var result = new ServerQueryResult();
            string steamDir = Path.Combine(gameDir ?? "", "NuclearOption_Data", "Plugins", "x86_64");
            if (Directory.Exists(steamDir))
                SetDllDirectory(steamDir);

            Environment.SetEnvironmentVariable("SteamAppId", NuclearOptionAppId.ToString());
            Environment.SetEnvironmentVariable("SteamGameId", NuclearOptionAppId.ToString());

            bool steamOk = false;
            try
            {
                steamOk = SteamAPI.Init();
            }
            catch (Exception ex)
            {
                result.Error = $"Steam initialization failed: {ex.Message}";
                WriteResult(outJsonPath, result);
                return;
            }

            if (!steamOk)
            {
                result.Error = "Steam client is not running. Start Steam to browse live Nuclear Option servers.";
                WriteResult(outJsonPath, result);
                return;
            }

            try
            {
                var serverMap = new Dictionary<string, DiscoveredServer>(StringComparer.OrdinalIgnoreCase);
                var lobbyMap = new Dictionary<ulong, DiscoveredServer>();
                bool serverListDone = false;
                bool lobbyListDone = false;

                // Dedicated server list query
                HServerListRequest listReq = HServerListRequest.Invalid;
                var serverResp = new ISteamMatchmakingServerListResponse(
                    (req, idx) =>
                    {
                        try
                        {
                            var details = SteamMatchmakingServers.GetServerDetails(req, idx);
                            if (details == null) return;
                            string ip = details.m_NetAdr.GetConnectionAddressString();
                            int colon = ip.LastIndexOf(':');
                            if (colon > 0) ip = ip[..colon];
                            int gamePort = details.m_NetAdr.GetConnectionPort();
                            int queryPort = details.m_NetAdr.GetQueryPort();
                            string key = $"{ip}:{gamePort}";

                            string rawName = details.GetServerName() ?? "";
                            var srv = new DiscoveredServer
                            {
                                Name = rawName,
                                CleanName = StripNommTag(rawName),
                                ModlistUrl = ExtractNommUrl(rawName),
                                IsLobby = false,
                                Ip = ip,
                                GamePort = gamePort,
                                QueryPort = queryPort,
                                SteamId = details.m_steamID.m_SteamID,
                                Players = Math.Max(0, details.m_nPlayers),
                                MaxPlayers = Math.Max(0, details.m_nMaxPlayers),
                                PingMs = Math.Max(0, details.m_nPing),
                                HasPassword = details.m_bPassword,
                                MapName = details.GetMap() ?? ""
                            };
                            ParseGameTags(details.GetGameTags() ?? "", srv);
                            serverMap[key] = srv;
                        }
                        catch { }
                    },
                    (_, _) => { },
                    (_, _) => { serverListDone = true; }
                );

                listReq = SteamMatchmakingServers.RequestInternetServerList(
                    new AppId_t(NuclearOptionAppId),
                    Array.Empty<MatchMakingKeyValuePair_t>(),
                    0,
                    serverResp);

                // P2P Lobby list query
                CallResult<LobbyMatchList_t> lobbyCallResult = CallResult<LobbyMatchList_t>.Create((cb, ioFail) =>
                {
                    try
                    {
                        if (!ioFail)
                        {
                            uint count = cb.m_nLobbiesMatching;
                            for (int i = 0; i < count; i++)
                            {
                                CSteamID lid = SteamMatchmaking.GetLobbyByIndex(i);
                                if (!lid.IsValid()) continue;

                                var srv = new DiscoveredServer
                                {
                                    IsLobby = true,
                                    LobbyId = lid.m_SteamID,
                                    GamePort = (int)(lid.m_SteamID & 0x7FFFFFFF),
                                    Players = SteamMatchmaking.GetNumLobbyMembers(lid),
                                    MaxPlayers = SteamMatchmaking.GetLobbyMemberLimit(lid),
                                    HostAddress = SteamMatchmaking.GetLobbyOwner(lid).m_SteamID.ToString()
                                };

                                int kvCount = SteamMatchmaking.GetLobbyDataCount(lid);
                                for (int k = 0; k < kvCount; k++)
                                {
                                    if (SteamMatchmaking.GetLobbyDataByIndex(lid, k, out string key, 256, out string val, 4096) && !string.IsNullOrEmpty(key))
                                        srv.Rules[key] = val ?? "";
                                }

                                ApplyRulesToServer(srv);
                                if (string.IsNullOrWhiteSpace(srv.Name))
                                    srv.Name = $"Lobby {srv.LobbyId % 100000}";
                                srv.CleanName = StripNommTag(srv.Name);
                                srv.ModlistUrl = ExtractNommUrl(srv.Name);
                                lobbyMap[lid.m_SteamID] = srv;
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        lobbyListDone = true;
                    }
                });

                SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
                SteamMatchmaking.AddRequestLobbyListResultCountFilter(200);
                SteamAPICall_t hLobby = SteamMatchmaking.RequestLobbyList();
                lobbyCallResult.Set(hLobby);

                // Pump callbacks up to 4.5s for lists
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 4500 && (!serverListDone || !lobbyListDone))
                {
                    SteamAPI.RunCallbacks();
                    Thread.Sleep(25);
                }

                if (listReq != HServerListRequest.Invalid)
                {
                    try { SteamMatchmakingServers.ReleaseRequest(listReq); } catch { }
                }

                // Steamworks ServerRules pass for discovered dedicated servers (up to 2.2s)
                var ruleQueries = new List<(HServerQuery Query, ISteamMatchmakingRulesResponse Resp, bool Done)>();
                var ruleDoneCount = 0;
                var dedicatedList = serverMap.Values.Where(s => !string.IsNullOrWhiteSpace(s.Ip) && s.QueryPort > 0).ToList();
                var pendingFlags = new bool[dedicatedList.Count];
                var activeQueries = new List<HServerQuery>();
                var keepAliveResponses = new List<ISteamMatchmakingRulesResponse>();

                for (int i = 0; i < dedicatedList.Count; i++)
                {
                    int idx = i;
                    var srv = dedicatedList[idx];
                    if (!IPAddress.TryParse(srv.Ip, out var ipAddr)) { pendingFlags[idx] = true; ruleDoneCount++; continue; }
                    byte[] octets = ipAddr.GetAddressBytes();
                    if (octets.Length != 4) { pendingFlags[idx] = true; ruleDoneCount++; continue; }
                    uint ipHostOrder = ((uint)octets[0] << 24) | ((uint)octets[1] << 16) | ((uint)octets[2] << 8) | octets[3];

                    var rr = new ISteamMatchmakingRulesResponse(
                        (key, val) =>
                        {
                            if (!string.IsNullOrEmpty(key))
                                srv.Rules[key] = val ?? "";
                        },
                        () =>
                        {
                            if (!pendingFlags[idx]) { pendingFlags[idx] = true; ruleDoneCount++; }
                        },
                        () =>
                        {
                            if (!pendingFlags[idx]) { pendingFlags[idx] = true; ruleDoneCount++; }
                        }
                    );
                    keepAliveResponses.Add(rr);
                    var q = SteamMatchmakingServers.ServerRules(ipHostOrder, (ushort)srv.QueryPort, rr);
                    if (q != HServerQuery.Invalid)
                        activeQueries.Add(q);
                    else
                    {
                        pendingFlags[idx] = true;
                        ruleDoneCount++;
                    }
                }

                sw.Restart();
                while (sw.ElapsedMilliseconds < 2200 && ruleDoneCount < dedicatedList.Count)
                {
                    SteamAPI.RunCallbacks();
                    Thread.Sleep(25);
                }

                foreach (var q in activeQueries)
                {
                    try { SteamMatchmakingServers.CancelServerQuery(q); } catch { }
                }

                result.Servers.AddRange(serverMap.Values);
                result.Servers.AddRange(lobbyMap.Values);

                // Collect Steam friends (playing Nuclear Option first, then other in-game, then online)
                try
                {
                    int fCount = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
                    var friends = new List<SteamFriendInfo>();
                    for (int i = 0; i < fCount; i++)
                    {
                        CSteamID fid = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                        if (!fid.IsValid()) continue;
                        var persona = SteamFriends.GetFriendPersonaState(fid);
                        bool isOnline = persona != EPersonaState.k_EPersonaStateOffline;
                        bool inGame = SteamFriends.GetFriendGamePlayed(fid, out FriendGameInfo_t gi);
                        uint appId = inGame ? (uint)gi.m_gameID.AppID().m_AppId : 0;
                        bool isNO = inGame && appId == NuclearOptionAppId;
                        if (!isOnline && !isNO) continue;

                        string ipStr = "";
                        if (isNO && gi.m_unGameIP != 0)
                        {
                            ipStr = $"{(gi.m_unGameIP >> 24) & 0xFF}.{(gi.m_unGameIP >> 16) & 0xFF}.{(gi.m_unGameIP >> 8) & 0xFF}.{gi.m_unGameIP & 0xFF}";
                        }

                        string rp = "";
                        try { rp = SteamFriends.GetFriendRichPresence(fid, "status") ?? ""; } catch { }
                        if (string.IsNullOrWhiteSpace(rp) && isNO)
                            rp = "Playing Nuclear Option";
                        else if (string.IsNullOrWhiteSpace(rp) && inGame)
                            rp = "In another game";
                        else if (string.IsNullOrWhiteSpace(rp))
                            rp = persona == EPersonaState.k_EPersonaStateAway ? "Away" : "Online";

                        friends.Add(new SteamFriendInfo
                        {
                            SteamId = fid.m_SteamID,
                            Name = SteamFriends.GetFriendPersonaName(fid) ?? "Unknown",
                            IsOnline = isOnline,
                            IsPlayingNuclearOption = isNO,
                            PlayingAppId = appId,
                            LobbyId = isNO ? gi.m_steamIDLobby.m_SteamID : 0,
                            ServerIp = ipStr,
                            ServerPort = isNO ? gi.m_usGamePort : 0,
                            RichPresence = rp
                        });
                    }
                    result.Friends = friends
                        .OrderByDescending(f => f.IsPlayingNuclearOption)
                        .ThenByDescending(f => f.PlayingAppId > 0)
                        .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                        .Take(50)
                        .ToList();
                }
                catch { }
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
            }
            finally
            {
                try { SteamAPI.Shutdown(); } catch { }
            }

            // Fast parallel pure-C# UDP A2S_RULES fallback for any dedicated server missing rules
            var missingRules = result.Servers.Where(s => !s.IsLobby && s.Rules.Count == 0 && !string.IsNullOrWhiteSpace(s.Ip) && s.QueryPort > 0).ToList();
            if (missingRules.Count > 0)
            {
                Parallel.ForEach(missingRules, new ParallelOptions { MaxDegreeOfParallelism = 12 }, srv =>
                {
                    try
                    {
                        var rules = QueryA2sRulesUdp(srv.Ip, srv.QueryPort, 1800);
                        foreach (var kv in rules)
                            srv.Rules[kv.Key] = kv.Value;
                    }
                    catch { }
                });
            }

            foreach (var srv in result.Servers)
                ApplyRulesToServer(srv);

            result.Servers = result.Servers
                .OrderByDescending(s => s.Players)
                .ThenBy(s => s.IsLobby)
                .ThenBy(s => s.PingMs == 0 ? 9999 : s.PingMs)
                .ThenBy(s => s.CleanName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            WriteResult(outJsonPath, result);
        }

        private static void WriteResult(string path, ServerQueryResult result)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(result, JsonOpts), Encoding.UTF8);
        }

        public static async Task<ServerQueryResult> QueryServersAsync(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
                return new ServerQueryResult { Error = "Game directory is not set. Configure it in Settings." };

            string tempFile = Path.Combine(Path.GetTempPath(), $"nohub_servers_{Guid.NewGuid():N}.json");
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                    return new ServerQueryResult { Error = "Could not locate NOHub executable for server query." };

                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--steam-query \"{gameDir}\" \"{tempFile}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                    return new ServerQueryResult { Error = "Failed to start Steam server query worker." };

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(16));
                try
                {
                    await proc.WaitForExitAsync(cts.Token);
                }
                catch (OperationCanceledException)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return new ServerQueryResult { Error = "Server query timed out." };
                }

                if (!File.Exists(tempFile))
                    return new ServerQueryResult { Error = "Steam query worker returned no data." };

                string json = await File.ReadAllTextAsync(tempFile);
                var parsed = JsonSerializer.Deserialize<ServerQueryResult>(json, JsonOpts);
                return parsed ?? new ServerQueryResult { Error = "Failed to parse server list response." };
            }
            catch (Exception ex)
            {
                return new ServerQueryResult { Error = ex.Message };
            }
            finally
            {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            }
        }

        private static void ParseGameTags(string tags, DiscoveredServer srv)
        {
            if (string.IsNullOrWhiteSpace(tags)) return;
            foreach (string raw in tags.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string part = raw.Trim();
                if (part.Length < 2) continue;
                char key = part[0];
                string val = part[1..];
                switch (key)
                {
                    case 'v': srv.GameVersion = val; break;
                    case 'm': srv.IsModded = val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                    case 'p': srv.HasPassword = val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                    case 't': srv.Mode = NormalizeMode(val); break;
                    case 'l': srv.Region = NormalizeRegion(val, srv.Name); break;
                    case 's': if (val != "0" && string.IsNullOrWhiteSpace(srv.StartTime)) srv.StartTime = val; break;
                }
            }
        }

        private static string NormalizeMode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim().ToLowerInvariant();
            if (s.Contains("pvp") || s == "1") return "PvP";
            if (s.Contains("pve") || s.Contains("coop") || s.Contains("co-op") || s == "0") return "PvE";
            return "";
        }

        private static string NormalizeRegion(string rawLoc, string serverName)
        {
            string combined = $"{rawLoc} {serverName}".ToUpperInvariant();
            if (Regex.IsMatch(combined, @"\b(EU|EU1|EU2|EUROPE|DE|GER|FR|UK|NL|PL|FI|SE)\b") || combined.Contains("[EU")) return "EU";
            if (Regex.IsMatch(combined, @"\b(US|USA|NA|US1|US2|EAST|WEST|CANADA|CA)\b") || combined.Contains("[US") || combined.Contains("[NA")) return "US / NA";
            if (Regex.IsMatch(combined, @"\b(ASIA|AS|JP|JAPAN|CN|CHINA|KR|KOREA|SG|SEA|HK|TW)\b") || combined.Contains("[ASIA") || combined.Contains("[CN") || combined.Contains("[JP")) return "ASIA";
            if (Regex.IsMatch(combined, @"\b(RU|RUS|RUSSIA|CIS|MSK)\b") || combined.Contains("[RU")) return "RU";
            if (Regex.IsMatch(combined, @"\b(AU|AUS|OCE|NZ|SYD|ANZ)\b") || combined.Contains("[OCE") || combined.Contains("[AU")) return "OCE";
            return "";
        }

        private static void ApplyRulesToServer(DiscoveredServer srv)
        {
            if (srv.Rules == null) return;

            if (srv.Rules.TryGetValue("name", out var n) && !string.IsNullOrWhiteSpace(n))
                srv.Name = n;
            if (srv.Rules.TryGetValue("ma", out var ma) && !string.IsNullOrWhiteSpace(ma))
                srv.MapName = ma;
            else if (srv.Rules.TryGetValue("map_name", out var mn) && !string.IsNullOrWhiteSpace(mn))
                srv.MapName = mn;

            if (srv.Rules.TryGetValue("mi", out var mi) && !string.IsNullOrWhiteSpace(mi))
                srv.MissionName = mi;
            else if (srv.Rules.TryGetValue("mission_name", out var mis) && !string.IsNullOrWhiteSpace(mis))
                srv.MissionName = mis;

            if (srv.Rules.TryGetValue("version", out var v) && !string.IsNullOrWhiteSpace(v))
                srv.GameVersion = v;
            if (srv.Rules.TryGetValue("modded_server", out var m) && !string.IsNullOrWhiteSpace(m))
                srv.IsModded = m == "1" || m.Equals("true", StringComparison.OrdinalIgnoreCase);
            if (srv.Rules.TryGetValue("has_password", out var hp) && !string.IsNullOrWhiteSpace(hp))
                srv.HasPassword = hp == "1" || hp.Equals("true", StringComparison.OrdinalIgnoreCase);
            if (srv.Rules.TryGetValue("HostAddress", out var ha) && !string.IsNullOrWhiteSpace(ha))
                srv.HostAddress = ha;
            if (srv.Rules.TryGetValue("start_time", out var st) && !string.IsNullOrWhiteSpace(st) && st != "no-game")
                srv.StartTime = st;
            else if (srv.Rules.TryGetValue("s", out var sShort) && !string.IsNullOrWhiteSpace(sShort) && sShort != "0" && sShort != "no-game")
                srv.StartTime = sShort;
            if (srv.Rules.ContainsKey("nomm_c") || srv.Rules.ContainsKey("nomm_v"))
                srv.IsModded = true;

            if (srv.Rules.TryGetValue("mission_description", out var md) && !string.IsNullOrWhiteSpace(md))
            {
                srv.Description = CleanRichText(md);
            }
            else
            {
                var sb = new StringBuilder();
                for (int i = 0; i < 10; i++)
                {
                    if (srv.Rules.TryGetValue($"d{i}", out var chunk) && !string.IsNullOrEmpty(chunk))
                        sb.Append(chunk);
                }
                if (sb.Length > 0)
                    srv.Description = CleanRichText(sb.ToString());
            }

            if (!string.IsNullOrWhiteSpace(srv.GameVersion) &&
                (srv.GameVersion.Contains("blueprinter", StringComparison.OrdinalIgnoreCase) || srv.GameVersion.Contains('_')))
            {
                srv.IsModded = true;
            }

            if (srv.Rules.TryGetValue("mission_pvp_type", out var pvpType) && !string.IsNullOrWhiteSpace(pvpType))
                srv.Mode = NormalizeMode(pvpType);
            if (string.IsNullOrEmpty(srv.Mode))
                srv.Mode = NormalizeMode($"{srv.Name} {srv.MissionName}");

            string locVal = srv.Rules.TryGetValue("HostLocation", out var hl) ? hl : "";
            if (string.IsNullOrEmpty(srv.Region))
                srv.Region = NormalizeRegion(locVal, srv.Name);
        }

        private static string ExtractNommUrl(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            var m = NommUrlRegex.Match(name);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        private static string StripNommTag(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            return NommUrlRegex.Replace(name, "").Trim();
        }

        private static string CleanRichText(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            string stripped = RichTextRegex.Replace(s, "");
            stripped = stripped.Replace("\r", " ").Replace("\n", " ");
            return Regex.Replace(stripped, @"\s+", " ").Trim();
        }

        public static List<NommPackageRef> ParseBlueprinterVersionMods(string gameVersion)
        {
            var list = new List<NommPackageRef>();
            if (string.IsNullOrWhiteSpace(gameVersion)) return list;
            int firstUs = gameVersion.IndexOf('_');
            if (firstUs < 0 || firstUs + 1 >= gameVersion.Length) return list;
            string tail = gameVersion[(firstUs + 1)..];
            // If it's a hashed 12-hex suffix, we cannot decode individual mods
            if (Regex.IsMatch(tail, @"^[0-9a-f]{12}$", RegexOptions.IgnoreCase))
                return list;

            // Split on "--" or "_--" which Blueprinter uses between mod entries
            var chunks = Regex.Split(tail, @"_?--");
            foreach (string rawChunk in chunks)
            {
                string c = rawChunk.Trim(' ', '_');
                if (string.IsNullOrEmpty(c)) continue;
                var m = Regex.Match(c, @"^(.+?)-v([0-9][0-9A-Za-z.\-]*)$", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    string slug = m.Groups[1].Value.Trim('_');
                    string ver = m.Groups[2].Value.Trim();
                    if (!string.IsNullOrEmpty(slug))
                        list.Add(new NommPackageRef { Id = slug, Version = ver });
                }
                else if (c.Contains("blueprinter", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(new NommPackageRef { Id = "com.nikkorap.blueprinter", Version = "" });
                }
            }
            return list;
        }

        public static int GetDeclaredModCount(DiscoveredServer srv)
        {
            if (srv == null) return 0;
            if (srv.Rules != null && srv.Rules.TryGetValue("nomm_c", out var cStr) && int.TryParse(cStr, out int c) && c >= 0)
            {
                if (srv.Rules.TryGetValue("nomm_v", out var v) && v == "2")
                    return c;
                // v1 chunks a JSON string across nomm_d0..nomm_d{c-1}
                var sb = new StringBuilder();
                for (int i = 0; i < c; i++)
                {
                    if (srv.Rules.TryGetValue($"nomm_d{i}", out var chunk))
                        sb.Append(chunk);
                }
                try
                {
                    var list = JsonSerializer.Deserialize<List<NommPackageRef>>(sb.ToString(), JsonOpts);
                    return list?.Count ?? 0;
                }
                catch { return 0; }
            }
            var bpMods = ParseBlueprinterVersionMods(srv.GameVersion);
            return bpMods.Count;
        }

        public static async Task<List<ServerModEntry>> ResolveServerModsAsync(
            DiscoveredServer srv,
            List<MergedModRecord> catalog,
            InstalledManifest installed,
            string gameDir = "")
        {
            var rawRefs = new List<NommPackageRef>();

            if (srv.Rules != null &&
                srv.Rules.TryGetValue("nomm_c", out var cStr) && int.TryParse(cStr, out int modCount) && modCount > 0 &&
                srv.Rules.TryGetValue("nomm_v", out var nommVer))
            {
                if (nommVer == "2")
                {
                    var hashLookup = BuildModHashLookup(catalog);
                    for (int i = 0; i < modCount; i++)
                    {
                        if (!srv.Rules.TryGetValue($"nomm_d{i}", out var token) || string.IsNullOrWhiteSpace(token))
                            continue;
                        if (token.EndsWith("UNK", StringComparison.Ordinal))
                        {
                            string rawId = token[..^3];
                            rawRefs.Add(new NommPackageRef { Id = rawId, Version = "" });
                        }
                        else if (hashLookup.TryGetValue(token.ToLowerInvariant(), out var resolved))
                        {
                            rawRefs.Add(resolved);
                        }
                        else
                        {
                            rawRefs.Add(new NommPackageRef { Id = $"Unknown mod ({token})", Version = "" });
                        }
                    }
                }
                else
                {
                    var sb = new StringBuilder();
                    for (int i = 0; i < modCount; i++)
                    {
                        if (srv.Rules.TryGetValue($"nomm_d{i}", out var chunk))
                            sb.Append(chunk);
                    }
                    try
                    {
                        var list = JsonSerializer.Deserialize<List<NommPackageRef>>(sb.ToString(), JsonOpts);
                        if (list != null) rawRefs.AddRange(list);
                    }
                    catch { }
                }
            }
            else if (!string.IsNullOrWhiteSpace(srv.ModlistUrl) && srv.ModlistUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    string json = await Http.GetStringAsync(srv.ModlistUrl);
                    var list = JsonSerializer.Deserialize<List<NommPackageRef>>(json, JsonOpts);
                    if (list != null) rawRefs.AddRange(list);
                }
                catch { }
            }
            else if (srv.IsModded)
            {
                var bpMods = ParseBlueprinterVersionMods(srv.GameVersion);
                if (bpMods.Count > 0)
                    rawRefs.AddRange(bpMods);
            }

            var catalogById = new Dictionary<string, MergedModRecord>(StringComparer.OrdinalIgnoreCase);
            var catalogByNorm = new Dictionary<string, MergedModRecord>(StringComparer.OrdinalIgnoreCase);
            if (catalog != null)
            {
                foreach (var rec in catalog)
                {
                    if (!string.IsNullOrWhiteSpace(rec.ModId) && !catalogById.ContainsKey(rec.ModId))
                        catalogById[rec.ModId] = rec;

                    string originId = rec.Mod?.OriginId ?? "";
                    if (!string.IsNullOrWhiteSpace(originId))
                    {
                        catalogById.TryAdd(originId, rec);
                        catalogByNorm.TryAdd(NormalizeSlug(originId), rec);
                    }

                    string stripped = rec.ModId.StartsWith("nomnom_", StringComparison.OrdinalIgnoreCase)
                        ? rec.ModId[7..] : rec.ModId;
                    catalogById.TryAdd(stripped, rec);
                    catalogByNorm.TryAdd(NormalizeSlug(stripped), rec);
                    if (!string.IsNullOrWhiteSpace(rec.Mod?.Name))
                        catalogByNorm.TryAdd(NormalizeSlug(rec.Mod.Name), rec);
                }
            }

            var result = new List<ServerModEntry>();
            foreach (var r in rawRefs)
            {
                if (string.IsNullOrWhiteSpace(r.Id)) continue;
                MergedModRecord catRec = null;
                if (!catalogById.TryGetValue(r.Id, out catRec))
                {
                    if (r.Id.Contains("blueprinter", StringComparison.OrdinalIgnoreCase))
                        catalogById.TryGetValue("blueprinter", out catRec);
                    if (catRec == null)
                        catalogByNorm.TryGetValue(NormalizeSlug(r.Id), out catRec);
                    if (catRec == null && catalog != null)
                    {
                        string needle = NormalizeSlug(r.Id);
                        if (needle.Length >= 5)
                        {
                            catRec = catalog.FirstOrDefault(c =>
                            {
                                string n1 = NormalizeSlug(c.Mod?.OriginId ?? "");
                                string n2 = NormalizeSlug(c.Mod?.Name ?? "");
                                return (n1.Length >= 5 && (needle.Contains(n1) || n1.Contains(needle))) ||
                                       (n2.Length >= 5 && (needle.Contains(n2) || n2.Contains(needle)));
                            });
                        }
                    }
                }

                InstalledModEntry inst = null;
                if (installed?.Mods != null)
                {
                    if (!installed.Mods.TryGetValue(r.Id, out inst) && catRec != null)
                        installed.Mods.TryGetValue(catRec.ModId, out inst);
                }

                if (r.Id.Equals("NOSMR", StringComparison.OrdinalIgnoreCase))
                {
                    bool nosmrInstalled = IsNosmrInstalled(gameDir);
                    result.Add(new ServerModEntry
                    {
                        ModId = "NOSMR",
                        DisplayName = "NOSMR (Server Mod Resolver)",
                        RequiredVersion = r.Version ?? "",
                        InstalledVersion = nosmrInstalled ? (r.Version ?? "installed") : "",
                        Author = "Combat787 / NOMM",
                        Description = "Server modlist & direct-connect helper plugin (ships with NOMM).",
                        Status = nosmrInstalled ? ServerModStatus.Installed : ServerModStatus.NotInCatalog
                    });
                    continue;
                }

                var entry = new ServerModEntry
                {
                    ModId = r.Id,
                    DisplayName = catRec?.Mod?.Name ?? r.Id,
                    RequiredVersion = r.Version ?? "",
                    InstalledVersion = inst?.Version ?? "",
                    Author = catRec?.Mod?.Author ?? "",
                    Description = catRec?.Mod?.Description ?? "",
                    CatalogRecord = catRec
                };

                if (catRec == null)
                {
                    entry.Status = inst != null ? ServerModStatus.Installed : ServerModStatus.NotInCatalog;
                    if (entry.Status == ServerModStatus.NotInCatalog)
                    {
                        entry.Description = r.Id.StartsWith("Unknown mod (", StringComparison.OrdinalIgnoreCase)
                            ? "Unlisted or older mod version not in NOHub/NOMNOM — check server description or Discord."
                            : "Custom or unlisted mod — search by name or check the server's Discord.";
                    }
                }
                else if (inst == null)
                {
                    entry.Status = ServerModStatus.Missing;
                }
                else if (!string.IsNullOrWhiteSpace(entry.RequiredVersion) &&
                         ModInstallService.CompareVersions(inst.Version, entry.RequiredVersion) != 0 &&
                         catRec.Mod.Versions.ContainsKey(entry.RequiredVersion))
                {
                    entry.Status = ServerModStatus.VersionMismatch;
                }
                else
                {
                    entry.Status = ServerModStatus.Installed;
                }

                result.Add(entry);
            }

            return result;
        }

        private static string NormalizeSlug(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        private static Dictionary<string, NommPackageRef> BuildModHashLookup(List<MergedModRecord> catalog)
        {
            var map = new Dictionary<string, NommPackageRef>(StringComparer.OrdinalIgnoreCase);
            if (catalog == null) return map;

            foreach (var rec in catalog)
            {
                if (rec?.Mod?.Versions == null || string.IsNullOrWhiteSpace(rec.ModId)) continue;

                var candidateIds = new HashSet<string>(StringComparer.Ordinal);
                void AddId(string id)
                {
                    if (string.IsNullOrWhiteSpace(id)) return;
                    candidateIds.Add(id);
                    candidateIds.Add(id.ToLowerInvariant());
                }

                AddId(rec.Mod.OriginId);
                AddId(rec.ModId);
                if (rec.ModId.StartsWith("nomnom_", StringComparison.OrdinalIgnoreCase))
                    AddId(rec.ModId[7..]);
                if (rec.ModId.Equals("blueprinter", StringComparison.OrdinalIgnoreCase))
                    AddId("com.nikkorap.blueprinter");

                foreach (var verKey in rec.Mod.Versions.Keys)
                {
                    string verTrim = verKey.TrimStart('v', 'V');
                    foreach (var cid in candidateIds)
                    {
                        map.TryAdd(ComputeNommHashPrefix(cid, verKey), new NommPackageRef { Id = rec.ModId, Version = verKey });
                        if (verTrim != verKey)
                            map.TryAdd(ComputeNommHashPrefix(cid, verTrim), new NommPackageRef { Id = rec.ModId, Version = verKey });
                    }
                }
            }

            // Pre-hash common Blueprinter & NOSMR versions (often absent from single-version catalog entries)
            for (int maj = 1; maj <= 2; maj++)
            {
                for (int min = 0; min <= 10; min++)
                {
                    for (int pat = 0; pat <= 25; pat++)
                    {
                        string v = $"{maj}.{min}.{pat}";
                        map.TryAdd(ComputeNommHashPrefix("com.nikkorap.blueprinter", v), new NommPackageRef { Id = "blueprinter", Version = v });
                        map.TryAdd(ComputeNommHashPrefix("NOSMR", v), new NommPackageRef { Id = "NOSMR", Version = v });
                        map.TryAdd(ComputeNommHashPrefix("nosmr", v), new NommPackageRef { Id = "NOSMR", Version = v });
                    }
                }
            }
            for (int min = 0; min <= 9; min++)
            {
                for (int pat = 0; pat <= 15; pat++)
                {
                    string v = $"0.{min}.{pat}";
                    map.TryAdd(ComputeNommHashPrefix("NOSMR", v), new NommPackageRef { Id = "NOSMR", Version = v });
                }
            }
            return map;
        }

        public static (bool Ok, string Message) LaunchSteam()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "steam://open/main",
                    UseShellExecute = true
                });
                return (true, "Launching Steam...");
            }
            catch { }

            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                string regExe = key?.GetValue("SteamExe") as string;
                if (!string.IsNullOrWhiteSpace(regExe) && File.Exists(regExe))
                {
                    Process.Start(new ProcessStartInfo { FileName = regExe, UseShellExecute = true });
                    return (true, "Launching Steam...");
                }
            }
            catch { }

            foreach (var p in new[]
            {
                @"C:\Program Files (x86)\Steam\steam.exe",
                @"C:\Program Files\Steam\steam.exe",
                @"D:\Steam\steam.exe"
            })
            {
                if (File.Exists(p))
                {
                    Process.Start(new ProcessStartInfo { FileName = p, UseShellExecute = true });
                    return (true, "Launching Steam...");
                }
            }

            return (false, "Could not locate Steam. Please start Steam manually.");
        }

        private static string ComputeNommHashPrefix(string id, string version)
        {
            byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{id}|{version}"));
            return $"{digest[0]:x2}{digest[1]:x2}{digest[2]:x2}";
        }

        public static bool HasBepInExInstalled(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) return false;
            return File.Exists(Path.Combine(gameDir, "winhttp.dll")) &&
                   File.Exists(Path.Combine(gameDir, "doorstop_config.ini")) &&
                   File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.Preloader.dll"));
        }

        public static bool IsNosmrInstalled(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) return false;
            string direct = Path.Combine(gameDir, "BepInEx", "plugins", "NOSMR", "NOSMR.dll");
            if (File.Exists(direct)) return true;
            try
            {
                string pluginsDir = Path.Combine(gameDir, "BepInEx", "plugins");
                if (Directory.Exists(pluginsDir) &&
                    Directory.EnumerateFiles(pluginsDir, "NOSMR.dll", SearchOption.AllDirectories).Any())
                    return true;
            }
            catch { }
            return false;
        }

        public static bool HasActiveBlueprinter(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) return false;
            try
            {
                string pluginsDir = Path.Combine(gameDir, "BepInEx", "plugins");
                if (!Directory.Exists(pluginsDir)) return false;
                return Directory.EnumerateFiles(pluginsDir, "*blueprinter*.dll", SearchOption.AllDirectories).Any();
            }
            catch { return false; }
        }

        public static int HoldNonNosmrPluginsForVanilla(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) return 0;
            string pluginsDir = Path.Combine(gameDir, "BepInEx", "plugins");
            if (!Directory.Exists(pluginsDir)) return 0;
            int count = 0;
            try
            {
                foreach (var dll in Directory.EnumerateFiles(pluginsDir, "*.dll", SearchOption.AllDirectories).ToList())
                {
                    string name = Path.GetFileName(dll);
                    if (name.Equals("NOSMR.dll", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        File.Move(dll, dll + VanillaHoldSuffix, true);
                        count++;
                    }
                    catch { }
                }
            }
            catch { }
            return count;
        }

        public static int RestoreVanillaHeldPlugins(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) return 0;
            string pluginsDir = Path.Combine(gameDir, "BepInEx", "plugins");
            if (!Directory.Exists(pluginsDir)) return 0;
            int count = 0;
            try
            {
                foreach (var held in Directory.EnumerateFiles(pluginsDir, "*" + VanillaHoldSuffix, SearchOption.AllDirectories).ToList())
                {
                    string orig = held[..^VanillaHoldSuffix.Length];
                    try
                    {
                        File.Move(held, orig, true);
                        count++;
                    }
                    catch { }
                }
            }
            catch { }
            return count;
        }

        public static async Task<(bool Ok, bool Downloaded, string Message)> EnsureNosmrInstalledAsync(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
                return (false, false, "Game directory is not configured.");
            if (IsNosmrInstalled(gameDir))
                return (true, false, "NOSMR already installed.");

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, NosmrDownloadUrl);
                req.Headers.TryAddWithoutValidation("User-Agent", "NOHub/2.2.0");
                using var resp = await Http.SendAsync(req);
                resp.EnsureSuccessStatusCode();
                byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.Length <= 4096 || bytes[0] != (byte)'M' || bytes[1] != (byte)'Z')
                    return (false, false, "Downloaded direct-connect plugin failed validation.");

                string dir = Path.Combine(gameDir, "BepInEx", "plugins", "NOSMR");
                Directory.CreateDirectory(dir);
                string dst = Path.Combine(dir, "NOSMR.dll");
                string tmp = dst + ".tmp";
                await File.WriteAllBytesAsync(tmp, bytes);
                File.Move(tmp, dst, overwrite: true);
                return (true, true, "Installed direct-connect helper.");
            }
            catch (Exception ex)
            {
                return (false, false, $"Failed to install direct-connect helper: {ex.Message}");
            }
        }

        public static void WriteNosmrConnectFile(string gameDir, DiscoveredServer srv)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(gameDir) || srv == null) return;

                string cfgDir = Path.Combine(gameDir, "BepInEx", "config");
                Directory.CreateDirectory(cfgDir);

                object payload = srv.IsLobby
                    ? new
                    {
                        host = !string.IsNullOrWhiteSpace(srv.HostAddress) ? srv.HostAddress : srv.LobbyId.ToString(),
                        port = 0,
                        password = (string)null,
                        steamId = 0UL
                    }
                    : new
                    {
                        host = !string.IsNullOrWhiteSpace(srv.Ip) ? srv.Ip : srv.SteamId.ToString(),
                        port = srv.GamePort,
                        password = (string)null,
                        steamId = srv.SteamId
                    };

                File.WriteAllText(Path.Combine(cfgDir, "nomm-connect.json"), JsonSerializer.Serialize(payload));
            }
            catch { }
        }

        public static string FormatUptime(string startTime)
        {
            if (string.IsNullOrWhiteSpace(startTime) || startTime == "0" || startTime == "no-game")
                return "—";
            DateTimeOffset startUtc;
            if (long.TryParse(startTime, out long epoch) && epoch > 1_000_000_000)
                startUtc = DateTimeOffset.FromUnixTimeSeconds(epoch);
            else if (!DateTimeOffset.TryParse(startTime, out startUtc))
                return "—";
            var span = DateTimeOffset.UtcNow - startUtc;
            if (span.TotalSeconds < 0 || span.TotalDays > 30) return "—";
            if (span.TotalHours >= 1) return $"{(int)span.TotalHours}h {span.Minutes:00}m";
            return $"{Math.Max(0, (int)span.TotalMinutes)}m";
        }

        private static Dictionary<string, string> QueryA2sRulesUdp(string ip, int queryPort, int timeoutMs)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var udp = new UdpClient();
            udp.Client.ReceiveTimeout = timeoutMs;
            udp.Client.SendTimeout = timeoutMs;
            var ep = new IPEndPoint(IPAddress.Parse(ip), queryPort);

            // Challenge request: FF FF FF FF 56 FF FF FF FF
            byte[] chalReq = { 0xFF, 0xFF, 0xFF, 0xFF, 0x56, 0xFF, 0xFF, 0xFF, 0xFF };
            udp.Send(chalReq, chalReq.Length, ep);
            byte[] resp = ReceiveA2sPacket(udp, ref ep);
            if (resp.Length < 9) return dict;

            if (resp[4] == 0x41) // Challenge response
            {
                byte[] req = { 0xFF, 0xFF, 0xFF, 0xFF, 0x56, resp[5], resp[6], resp[7], resp[8] };
                udp.Send(req, req.Length, ep);
                resp = ReceiveA2sPacket(udp, ref ep);
            }

            if (resp.Length < 7 || resp[4] != 0x45) return dict; // 'E' = A2S_RULES response
            int offset = 5;
            ushort count = BitConverter.ToUInt16(resp, offset);
            offset += 2;
            for (int i = 0; i < count && offset < resp.Length; i++)
            {
                string key = ReadNullTermUtf8(resp, ref offset);
                string val = ReadNullTermUtf8(resp, ref offset);
                if (!string.IsNullOrEmpty(key))
                    dict[key] = val;
            }
            return dict;
        }

        private static byte[] ReceiveA2sPacket(UdpClient udp, ref IPEndPoint ep)
        {
            byte[] first = udp.Receive(ref ep);
            if (first.Length < 9) return first;
            int header = BitConverter.ToInt32(first, 0);
            if (header == -1) return first; // Single packet (0xFFFFFFFF)
            if (header != -2) return first; // Unknown

            // Multi-packet split (0xFEFFFFFF)
            int total = first[8];
            var chunks = new byte[total][];
            void Store(byte[] pkt)
            {
                if (pkt.Length < 10) return;
                int idx = pkt[9];
                if (idx >= 0 && idx < total)
                {
                    int payloadStart = 12;
                    if (payloadStart > pkt.Length) payloadStart = 10;
                    chunks[idx] = pkt[payloadStart..];
                }
            }
            Store(first);
            int got = chunks.Count(c => c != null);
            while (got < total)
            {
                byte[] next = udp.Receive(ref ep);
                if (next.Length < 10 || BitConverter.ToInt32(next, 0) != -2) break;
                Store(next);
                int now = chunks.Count(c => c != null);
                if (now == got) break;
                got = now;
            }
            using var ms = new MemoryStream();
            foreach (var c in chunks)
                if (c != null) ms.Write(c, 0, c.Length);
            return ms.ToArray();
        }

        private static string ReadNullTermUtf8(byte[] buf, ref int offset)
        {
            int start = offset;
            while (offset < buf.Length && buf[offset] != 0)
                offset++;
            string s = Encoding.UTF8.GetString(buf, start, offset - start);
            if (offset < buf.Length) offset++;
            return s;
        }
    }
}
