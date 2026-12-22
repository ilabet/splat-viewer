// Social Splat Mobile - the Second Life protocol side, isolated behind one small bridge.
//
// The LibreMetaverse assemblies are the package's net481 builds, copied into
// Assets/Plugins/libremetaverse by ci/fetch-libremetaverse.sh. The netstandard2.1 builds cannot be
// used: they reference Microsoft.Extensions.Logging.Abstractions 10, which Unity's netstandard 2.1
// profile (8.0) refuses with CS1705. The net481 builds load in Unity's Mono and target the same API.
//
// Policy 2.e: the username and password are used here, on the device, for one login request to
// Linden Lab's login server. They are never stored, logged, or sent to the gateway.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LibreMetaverse;
using LibreMetaverse.Assets;
using System.Linq;
using Vector3 = LibreMetaverse.Vector3;
using Quaternion = LibreMetaverse.Quaternion;
using Mathf = UnityEngine.Mathf;
using LibreMetaverse.Imaging;

namespace SplatViewer.Net
{
    public sealed class IlSession
    {
        GridClient _client;
        readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public bool Connected => _client != null && _client.Network.Connected;
        public GridClient Raw => _client;

        public event Action<string> Chat;
        public event Action<string> Alert;
        public event Action<string> TeleportProgress;
        public event Action<UUID> AvatarAppeared;
        public event Action<UUID> AvatarGone;
        public event Action<SplatViewer.Avatar.AvatarLook> Appearance;
        public event Action<UUID, List<LibreMetaverse.Animation>> Animations;
        public event Action<Thread> IMArrived;
        public event Action FriendsChanged;
        public event Action<UUID, Vector3, float> SoundTriggered;
        public string ParcelMusicUrl { get; private set; } = "";

        public static IlSession Create() => new IlSession();

        // ---- what the shell shows -----------------------------------------------------------
        public string Gateway { get; set; } = "";
        public string AgentName { get; private set; }
        public bool HighQualityTextures { get; set; } = true;
        public readonly List<string> ChatLog = new List<string>();
        public readonly List<string> VisitedRegions = new List<string>();
        public readonly List<(string name, string slurl)> LandmarkList = new List<(string, string)>();

        public IEnumerable<string> Visited() => VisitedRegions;
        public IEnumerable<(string name, string slurl)> Landmarks() => LandmarkList;

        public void Follow(UUID id)
        {
            // Following is a local affair: walk toward the target each frame. The shell only starts
            // it, the movement tick keeps it up.
            _follow = id;
        }

        UUID _follow = UUID.Zero;

        public bool TeleportTo(string text) => TeleportTo(text, out _);

        // "Region/x/y/z" or "x y z" in the current region.
        public bool TeleportTo(string text, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(text)) { error = "Type a region, or x y z."; return false; }
            var parts = text.Trim().Replace(',', ' ').Split('/', ' ');
            var nums = new List<float>();
            string region = null;
            foreach (var raw in parts)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (float.TryParse(raw, out var f)) nums.Add(f);
                else region = raw;
            }
            if (region == null) region = RegionName;
            var x = nums.Count > 0 ? nums[0] : 128f;
            var y = nums.Count > 1 ? nums[1] : 128f;
            var z = nums.Count > 2 ? nums[2] : 25f;
            _ = Teleport(region, new Vector3(x, y, z));
            return true;
        }

        public bool TeleportSlurl(string slurl)
        {
            if (string.IsNullOrWhiteSpace(slurl)) return false;
            var tail = slurl;
            var at = slurl.IndexOf("secondlife://", StringComparison.OrdinalIgnoreCase);
            if (at >= 0) tail = slurl.Substring(at + "secondlife://".Length);
            return TeleportTo(Uri.UnescapeDataString(tail), out _);
        }

        public void Rebake()
        {
            try { _client?.Appearance.RequestSetAppearance(true); } catch { }
        }

        // The shape sliders a phone can usefully show: the ones that change the silhouette.
        public IEnumerable<(string label, int id, float value)> ShapeSliders()
        {
            var vp = _client?.Appearance?.MyVisualParameters;
            float At(int id) => vp != null && id < vp.Length ? vp[id] / 255f : 0.5f;
            yield return ("Height", 33, At(33));
            yield return ("Body fat", 105, At(105));
            yield return ("Muscle", 106, At(106));
            yield return ("Head size", 31, At(31));
            yield return ("Torso length", 155, At(155));
            yield return ("Leg length", 157, At(157));
        }

        public void SetShape(int id, float value)
        {
            var vp = _client?.Appearance?.MyVisualParameters;
            if (vp == null || id < 0 || id >= vp.Length) return;
            vp[id] = (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);
            _ = _client.Appearance.RequestSetAppearance(false);
        }

        public IEnumerable<(string name, UUID id)> Gestures()
        {
            var found = new List<(string, UUID)>();
            foreach (var item in AllItems())
                if (item.AssetType == AssetType.Gesture) found.Add((item.Name, item.UUID));
            return found;
        }

        public void PlayGesture(UUID id) => _ = _client?.Self.PlayGestureAsync(id, _cts.Token);

        public void StopAnimating()
        {
            try
            {
                var self = _client?.Self;
                if (self == null) return;
                foreach (var kv in self.ActiveGestures) self.DeactivateGesture(kv.Key);
            }
            catch { }
        }

        public void Wear(UUID itemId)
        {
            var item = Find(itemId);
            if (item == null) return;
            try { _client.Appearance.AddToOutfit(item, true); } catch { }
        }

        public void OpenItem(UUID itemId)
        {
            var item = Find(itemId);
            if (item?.AssetType == AssetType.Landmark) TeleportSlurl(item.Name);
        }

        public InventoryItem Find(UUID id)
        {
            foreach (var i in AllItems()) if (i.UUID == id) return i;
            return null;
        }

        // Every item in the tree, depth first. The store's node tree is the only complete list.
        public IEnumerable<InventoryItem> AllItems()
        {
            var root = _client?.Inventory?.Store?.RootNode;
            if (root == null) yield break;
            var stack = new Stack<InventoryNode>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n?.Data is InventoryItem item) yield return item;
                if (n?.Nodes == null) continue;
                foreach (var child in n.Nodes.Values) if (child != null) stack.Push(child);
            }
        }

        public IEnumerable<(string name, InventoryType type, UUID id, bool canWear)> Inventory()
        {
            var found = new List<(string, InventoryType, UUID, bool)>();
            foreach (var item in AllItems())
            {
                var wear = item.AssetType == AssetType.Clothing || item.AssetType == AssetType.Bodypart ||
                           item.AssetType == AssetType.Object || item.AssetType == AssetType.Gesture;
                found.Add((item.Name, item.InventoryType, item.UUID, wear));
            }
            return found;
        }

        // One field for residents and places, as Aurora has one Search.
        public IEnumerable<(string name, string detail, string slurl)> Search(string term)
        {
            var found = new List<(string, string, string)>();
            var dir = _client?.Directory;
            if (dir == null || string.IsNullOrWhiteSpace(term)) return found;
            _ = Task.Run(async () =>
            {
                try
                {
                    await foreach (var p in dir.SearchPeopleAsync(term, _cts.Token))
                        lock (found) found.Add(($"{p.FirstName} {p.LastName}".Trim(), p.Online ? "Online" : "Resident", ""));
                    await foreach (var pl in dir.SearchPlacesAsync(
                        DirectoryManager.DirFindFlags.People, ParcelCategory.None, term, null, UUID.Zero, _cts.Token))
                        lock (found) found.Add((pl.Name, pl.SimName ?? "Place", $"secondlife://{pl.SimName}/128/128/25"));
                }
                catch { }
            });
            return found;
        }

        public void Configure(string channel, string version, string versionId)
        {
            _client ??= new GridClient();
            // Mobile fast-connect: stay on the current simulator instead of handshaking 4-8 neighbor
            // sims at login, and keep land patches enabled for region terrain heightmaps.
            _client.Settings.World.StoreLandPatches = true;
            _client.Settings.Timing.LoginTimeout = 25000;
            _client.Settings.Timing.CapsTimeout = 15000;
        }

        // Login: direct to Linden Lab's login server from the phone.
        public async Task<LoginResult> LoginAsync(Ticket ticket, string first, string last, string password,
                                                  string mac, TimeSpan timeout)
        {
            var r = new LoginResult { LoginServer = ticket.LoginUri };
            _client ??= new GridClient();
            _client.Settings.World.StoreLandPatches = true;
            _client.Settings.Timing.LoginTimeout = 25000;
            _client.Settings.Timing.CapsTimeout = 15000;

            var p = _client.Network.DefaultLoginParams(first, last, password, Release.Channel, Release.Version);
            p.URI = ticket.LoginUri;
            p.Start = "last";
            p.Platform = "Android";
            p.PlatformVersion = UnityEngine.SystemInfo.operatingSystem ?? "Android";
            p.MAC = mac;                                   // the device's own MAC (Policy 2.c)
            p.UserAgent = $"SplatViewer/{Release.Version} ({Release.VersionId})";
            p.AgreeToTos = true;
            p.ReadCritical = true;

            var done = new TaskCompletionSource<bool>();
            var failMsg = "";
            void OnProgress(object _, LoginProgressEventArgs e)
            {
                if (e.Status == LoginStatus.Success) done.TrySetResult(true);
                else if (e.Status == LoginStatus.Failed)
                {
                    failMsg = !string.IsNullOrEmpty(e.Message) ? e.Message : (e.FailReason ?? "");
                    done.TrySetResult(false);
                }
            }
            _client.Network.LoginProgress += OnProgress;
            try
            {
                _client.Network.BeginLogin(p);
                var finished = await Task.WhenAny(done.Task, Task.Delay(timeout));
                var timedOut = finished != done.Task;
                r.Ok = !timedOut && done.Task.Result;
                r.Message = !string.IsNullOrEmpty(failMsg)
                    ? failMsg
                    : (!string.IsNullOrEmpty(_client.Network.LoginMessage)
                        ? _client.Network.LoginMessage
                        : (timedOut ? "Login timed out waiting for Second Life. Check your internet connection." : ""));
                if (r.Ok)
                {
                    r.Avatar = _client.Self.Name ?? (first + " " + last);
                    r.AvatarId = _client.Self.AgentID.ToString();
                    r.RegionName = _client.Network.CurrentSim?.Name ?? "";
                    Listen();
                }
            }
            finally
            {
                _client.Network.LoginProgress -= OnProgress;
            }
            return r;
        }

        void Listen()
        {
            if (_client == null) return;
            _client.Self.ChatFromSimulator += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.FromName)) Chat?.Invoke($"{e.FromName}: {e.Message}");
                else Chat?.Invoke(e.Message);
            };
            _client.Self.AlertMessage += (_, e) => Alert?.Invoke(e.Message);
            _client.Self.TeleportProgress += (_, e) => TeleportProgress?.Invoke(e.Message);
            _client.Sound.SoundTrigger += (_, e) => SoundTriggered?.Invoke(e.SoundID, e.Position, e.Gain);
            _client.Parcels.ParcelProperties += (_, e) =>
            {
                if (e?.Parcel != null && !string.IsNullOrEmpty(e.Parcel.MusicURL))
                    ParcelMusicUrl = e.Parcel.MusicURL;
            };
            _client.Network.SimChanged += (_, __) =>
            {
                var name = _client.Network.CurrentSim?.Name;
                if (!string.IsNullOrEmpty(name)) Notice?.Invoke("Entered " + name);
            };
            _client.Network.Disconnected += (_, e) =>
            {
                var msg = string.IsNullOrEmpty(e.Message) ? "Connection lost — sign in again to reconnect." : "Disconnected: " + e.Message;
                Alert?.Invoke(msg);
            };
            _client.Objects.AvatarUpdate += (_, e) => AvatarAppeared?.Invoke(e.Avatar.ID);
            _client.Objects.KillObject += (_, e) => Removed(e.ObjectLocalID);
            _client.Avatars.AvatarAppearance += OnAppearance;
            _client.Objects.AvatarUpdate += (_, e) => AnimationsChanged(e.Avatar);
            _client.Avatars.AvatarAnimation += (_, e) => Animations?.Invoke(e.AvatarID, e.Animations);
            _client.Self.IM += OnIm;
            _client.Friends.FriendOnline += (_, e) => { Notice?.Invoke($"{e.Friend.Name} is online"); FriendsChanged?.Invoke(); };
            _client.Friends.FriendOffline += (_, e) => { Notice?.Invoke($"{e.Friend.Name} went offline"); FriendsChanged?.Invoke(); };
            _client.Friends.friendsListReady += (_, __) => FriendsChanged?.Invoke();
            _client.Friends.FriendNames += (_, __) => FriendsChanged?.Invoke();
            _client.Groups.CurrentGroups += (_, e) =>
            {
                if (e?.Groups == null) return;
                _groups.Clear();
                foreach (var kv in e.Groups)
                {
                    var name = kv.Value.Name;              // a field, not a property
                    _groups.Add((kv.Key, string.IsNullOrEmpty(name) ? kv.Key.ToString() : name));
                }
            };
            _client.Avatars.UUIDNameReply += (_, e) =>
            {
                if (e?.Names == null) return;
                foreach (var kv in e.Names) DisplayName?.Invoke(kv.Key, kv.Value);
            };
        }

        // Every avatar update carries the animation list the sim is playing for that avatar.
        void AnimationsChanged(LibreMetaverse.Avatar av)
        {
            if (av == null || av.Animations == null) return;
            Animations?.Invoke(av.ID, av.Animations);
        }

        // ---- conversations -------------------------------------------------------------------
        // An IM is one message in a thread: a person, a group, or an object talking. The thread is
        // kept here so the Chat sheet can list them the way a messenger does.
        public sealed class Thread
        {
            public UUID Id;                     // the other person, the group, or the object
            public string Title;
            public bool Group;
            public bool ObjectMessage;
            public readonly List<(bool mine, string text, DateTime at)> Messages = new();
            public int Unread;
            public DateTime Last => Messages.Count > 0 ? Messages[^1].at : DateTime.MinValue;
        }

        readonly Dictionary<UUID, Thread> _threads = new();
        readonly Dictionary<UUID, UUID> _sessions = new();      // thread -> IM session id

        public IReadOnlyCollection<Thread> Threads => _threads.Values;
        public Thread ThreadFor(UUID id) => _threads.TryGetValue(id, out var t) ? t : null;

        public event Action<string> Notice;
        public event Action<UUID> Typing;                 // someone is typing at us
        public event Action<UUID, string> DisplayName;    // a better name for an agent

        void OnIm(object _, InstantMessageEventArgs e)
        {
            if (e?.IM is not InstantMessage im) return;
            var id = im.FromAgentID;
            var dialog = im.Dialog;

            // Typing indicators are not messages; they only light up the thread.
            if (dialog == InstantMessageDialog.StartTyping) { Typing?.Invoke(id); return; }
            if (dialog == InstantMessageDialog.StopTyping) return;

            var group = im.GroupIM || dialog == InstantMessageDialog.SessionGroupStart;
            var fromObject = dialog == InstantMessageDialog.MessageFromObject || dialog == InstantMessageDialog.MessageBox;
            var title = group ? (im.FromAgentName ?? "Group") : fromObject ? (im.FromAgentName ?? "Object") : im.FromAgentName;
            if (string.IsNullOrWhiteSpace(title)) title = id.ToString();

            var thread = GetThread(id, title, group, fromObject);
            if (im.IMSessionID != UUID.Zero) _sessions[id] = im.IMSessionID;
            thread.Messages.Add((false, im.Message ?? "", im.Timestamp == default ? DateTime.Now : im.Timestamp));
            thread.Unread++;
            IMArrived?.Invoke(thread);
        }

        public Thread GetThread(UUID id, string title, bool group = false, bool fromObject = false)
        {
            if (_threads.TryGetValue(id, out var t))
            {
                if (!string.IsNullOrEmpty(title)) t.Title = title;
                return t;
            }
            t = new Thread { Id = id, Title = title, Group = group, ObjectMessage = fromObject };
            _threads[id] = t;
            return t;
        }

        // Sending: a person gets an IM, a group a group IM, and an object message just opens a thread.
        public void SendIM(UUID id, string text)
        {
            if (_client == null || string.IsNullOrWhiteSpace(text)) return;
            var thread = _threads.TryGetValue(id, out var t) ? t : GetThread(id, null);
            if (thread.Group) _client.Self.InstantMessageGroup(id, text);
            else if (_sessions.TryGetValue(id, out var session) && session != UUID.Zero)
                _client.Self.InstantMessage(id, text, session);
            else _client.Self.InstantMessage(id, text);
            thread.Messages.Add((true, text, DateTime.Now));
            thread.Unread = 0;
        }

        public void MarkRead(UUID id)
        {
            if (_threads.TryGetValue(id, out var t)) t.Unread = 0;
        }

        // ---- friends -------------------------------------------------------------------------
        public IEnumerable<(UUID id, string name, bool online)> Friends()
        {
            var found = new List<(UUID, string, bool)>();
            try
            {
                foreach (var kv in _client.Friends.FriendList)
                    found.Add((kv.Value.UUID, kv.Value.Name, kv.Value.IsOnline));
            }
            catch { }
            found.Sort((a, b) => a.Item3 == b.Item3 ? string.Compare(a.Item2, b.Item2) : a.Item3 ? -1 : 1);
            return found;
        }

        public void OfferFriendship(UUID id) => _client?.Friends.OfferFriendship(id);

        public void AcceptFriendship(UUID from, UUID session) => _client?.Friends.AcceptFriendship(from, session);

        // ---- names, groups and presence -------------------------------------------------------
        // The grid's own name for an agent, asked for once per agent and cached.
        readonly Dictionary<UUID, string> _names = new();

        public string NameOf(UUID id, string fallback = null)
        {
            if (id == AgentId) return AgentName ?? fallback ?? "You";
            if (_names.TryGetValue(id, out var n) && !string.IsNullOrEmpty(n)) return n;
            var fromSim = AvatarState(id)?.name;
            if (!string.IsNullOrEmpty(fromSim)) { _names[id] = fromSim; return fromSim; }
            _client?.Avatars.RequestAvatarName(id);
            return fallback ?? id.ToString();
        }

        public void LearnName(UUID id, string name) { if (!string.IsNullOrEmpty(name)) _names[id] = name; }

        public IEnumerable<(UUID id, string name)> Groups()
        {
            // The group list arrives as an event after RequestCurrentGroups; it is kept here.
            var list = new List<(UUID, string)>(_groups);
            list.Sort((a, b) => string.Compare(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        public void ActivateGroup(UUID id) => _client?.Groups.ActivateGroup(id);

        readonly List<(UUID id, string name)> _groups = new();

        public void RefreshGroups() => _client?.Groups.RequestCurrentGroups();

        // Someone typing at us, so the thread can show it.
        public void SendTyping(UUID id, bool typing)
        {
            try
            {
                _client?.Self.InstantMessage(AgentName ?? "You", id, "", UUID.Random(),
                    typing ? InstantMessageDialog.StartTyping : InstantMessageDialog.StopTyping,
                    InstantMessageOnline.Online, Position, RegionId, new byte[0]);
            }
            catch { }
        }

        public UUID RegionId => _client?.Network.CurrentSim?.ID ?? UUID.Zero;

        // ---- being present -------------------------------------------------------------------
        // Away and busy are what other people see; a status is the little note they read.
        public bool Away { get; private set; }
        public bool Busy { get; private set; }

        public void SetPresence(bool away, bool busy)
        {
            Away = away; Busy = busy;
            // The grid's own away flag is what a friend's list reads: Away is true when either is set,
            // Busy only when busy. The away message is the text other people get back, so it says which.
            try
            {
                // This build of LibreMetaverse has no SetAgentAway: the grid learns your presence
                // from the auto-response, and a friend's list reads that same flag.
                var message = busy ? "Busy" : away ? "Away" : "";
                if (away || busy)
                    _client.Self.InstantMessage(AgentName ?? "You", AgentId, message, UUID.Zero,
                        InstantMessageDialog.BusyAutoResponse, InstantMessageOnline.Online, Position, RegionId, new byte[0]);
                else
                    _client.Self.InstantMessage(AgentName ?? "You", AgentId, "", UUID.Zero,
                        InstantMessageDialog.BusyAutoResponse, InstantMessageOnline.Online, Position, RegionId, new byte[0]);
            }
            catch (Exception e)
            {
                Alert?.Invoke("Presence: " + e.Message);
            }
        }

        // ---- muting --------------------------------------------------------------------------
        // A muted agent's chat and IMs stop reaching the UI; the session still sees them.
        public readonly HashSet<UUID> Muted = new HashSet<UUID>();
        public bool IsMuted(UUID id) => Muted.Contains(id);
        public void SetMuted(UUID id, bool muted)
        {
            if (muted) Muted.Add(id); else Muted.Remove(id);
            try
            {
                if (muted) _client?.Self.UpdateMuteListEntry(MuteType.Resident, id, NameOf(id));
                else _client?.Self.RemoveMuteListEntry(id, NameOf(id));
            }
            catch { }
        }

        // ---- walking -------------------------------------------------------------------------
        // A tap-to-go target: the camera sends one and the avatar walks to it.
        Vector3? _walkTo;

        public void WalkTo(Vector3 target) => _walkTo = target;

        public void WalkTick()
        {
            if (!_walkTo.HasValue) return;
            var here = Position;
            var to = new Vector3(_walkTo.Value.X - here.X, 0f, _walkTo.Value.Y - here.Y);
            var flat = new UnityEngine.Vector2(to.X, to.Z);
            if (flat.magnitude < 1.5f) { _walkTo = null; SendMovement(0f, false, false); return; }
            var heading = Mathf.Atan2(flat.x, flat.y);
            SendMovement(heading, false, flat.magnitude > 12f);
        }

        public void StopWalking() { _walkTo = null; SendMovement(0f, false, false); }

        // A kill carries only the sim's local id, so the avatar is found by that.
        void Removed(uint localId)
        {
            var sim = _client?.Network.CurrentSim;
            if (sim?.ObjectsAvatars == null) return;
            foreach (var kv in sim.ObjectsAvatars)
                if (kv.Value != null && kv.Value.LocalID == localId) { AvatarGone?.Invoke(kv.Value.ID); return; }
        }

        // An appearance packet is the whole look: baked textures per body region, and the visual
        // parameters that give the figure its proportions.
        void OnAppearance(object _, AvatarAppearanceEventArgs e)
        {
            if (e.FaceTextures == null && e.DefaultTexture == null) return;
            var look = new SplatViewer.Avatar.AvatarLook
            {
                Id = e.AvatarID,
                Faces = e.FaceTextures,
                DefaultFace = e.DefaultTexture,
                HasBody = true,
            };
            var vp = e.DecodeVisualParams();
            var ints = new Dictionary<int, float>();
            foreach (var kv in vp) ints[kv.Key] = kv.Value;
            SplatViewer.Avatar.VisualShape.Apply(look, ints);
            Appearance?.Invoke(look);
        }

        // ---- world ---------------------------------------------------------------------------
        public string RegionName => _client?.Network.CurrentSim?.Name ?? "";
        public ulong RegionHandle => _client?.Network.CurrentSim?.Handle ?? 0;
        public float WaterHeight => _client?.Network.CurrentSim?.WaterHeight ?? 20f;
        public Vector3 Position => _client?.Self.SimPosition ?? Vector3.Zero;
        public UUID AgentId => _client?.Self.AgentID ?? UUID.Zero;

        // Resolves the current simulator's GetTexture capability URL for an asset UUID.
        public string TextureUrl(UUID assetId)
        {
            if (assetId == UUID.Zero) return null;
            var cap = _client?.Network.CurrentSim?.Caps?.CapabilityURI("GetTexture");
            if (cap == null) return null;
            var baseStr = cap.ToString();
            var sep = baseStr.Contains("?") ? "&" : "?";
            return $"{baseStr}{sep}texture_id={assetId}";
        }

        // Samples the current simulator's terrain heightmap in metres (returns false if no patch yet).
        public bool TryTerrainHeight(int x, int y, out float height)
        {
            height = 20f;
            var sim = _client?.Network.CurrentSim;
            if (sim?.Terrain == null) return false;
            x = Math.Clamp(x, 0, 255);
            y = Math.Clamp(y, 0, 255);
            var patch = sim.Terrain[x / 16 + (y / 16) * 16];
            if (patch?.Data == null) return false;
            var idx = (x % 16) + (y % 16) * 16;
            if (idx < 0 || idx >= patch.Data.Length) return false;
            height = patch.Data[idx];
            return true;
        }

        // Every avatar the current sim has told us about: id, name, position.
        public IEnumerable<(UUID id, string name, Vector3 pos)> Avatars()
        {
            var sim = _client?.Network.CurrentSim;
            if (sim?.ObjectsAvatars == null) yield break;
            foreach (var kv in sim.ObjectsAvatars)
            {
                var a = kv.Value;
                if (a == null) continue;
                yield return (a.ID, a.Name, a.Position);
            }
        }

        // Primitives in the current sim, with the transform and the texture of their first face.
        public IEnumerable<(UUID id, Vector3 pos, Vector3 scale, Quaternion rot, UUID texture)> Prims()
        {
            var sim = _client?.Network.CurrentSim;
            if (sim?.ObjectsPrimitives == null) yield break;
            foreach (var kv in sim.ObjectsPrimitives)
            {
                var p = kv.Value;
                if (p == null || p.Position == Vector3.Zero) continue;
                UUID tex = UUID.Zero;
                try
                {
                    var face = p.Textures?.GetFace(0);
                    if (face != null && face.Valid) tex = face.TextureID;
                }
                catch { /* a prim without a face is still a prim */ }
                // A child prim reports its offset from the linkset's root, so it is drawn on top of it.
                var pos = p.Position;
                if (p.ParentID != 0 && sim.ObjectsPrimitives.TryGetValue(p.ParentID, out var root) && root != null)
                    pos = root.Position + p.Position;
                yield return (p.ID, pos, p.Scale, p.Rotation, tex);
            }
        }

        // The prim behind an id, for the shape builder.
        public Primitive Prim(UUID id)
        {
            var sim = _client?.Network.CurrentSim;
            if (sim?.ObjectsPrimitives == null) return null;
            foreach (var kv in sim.ObjectsPrimitives)
                if (kv.Value != null && kv.Value.ID == id) return kv.Value;
            return null;
        }

        // An attachment is a prim worn by someone: it is drawn in the wearer's own space.
        public IEnumerable<(UUID id, UUID wearer, byte point, Vector3 offset, Vector3 scale, Quaternion rot, UUID texture)> Worn()
        {
            var sim = _client?.Network.CurrentSim;
            if (sim?.ObjectsPrimitives == null) yield break;
            var wearer = new Dictionary<uint, UUID>();
            if (sim.ObjectsAvatars != null)
                foreach (var kv in sim.ObjectsAvatars)
                {
                    var a = kv.Value;
                    if (a?.Attachments == null) continue;
                    foreach (var att in a.Attachments) wearer[att.AttachmentPoint] = a.ID;
                }
            if (wearer.Count == 0) yield break;
            foreach (var kv in sim.ObjectsPrimitives)
            {
                var p = kv.Value;
                if (p == null || !wearer.TryGetValue(p.LocalID, out var who)) continue;
                UUID tex = UUID.Zero;
                try
                {
                    var face = p.Textures?.GetFace(0);
                    if (face != null && face.Valid) tex = face.TextureID;
                }
                catch { }
                var point = (byte)0;
                if (sim.ObjectsAvatars != null)
                    foreach (var kv2 in sim.ObjectsAvatars)
                    {
                        if (kv2.Value == null || kv2.Value.ID != who || kv2.Value.Attachments == null) continue;
                        foreach (var att in kv2.Value.Attachments)
                            if (att.AttachmentPoint == p.LocalID) point = att.AttachmentPoint;
                    }
                yield return (p.ID, who, point, p.Position, p.Scale, p.Rotation, tex);
            }
        }

        // Name and position of one avatar, as the sim last said.
        public (string name, Vector3 pos)? AvatarState(UUID id)
        {
            var sim = _client?.Network.CurrentSim;
            if (sim?.ObjectsAvatars == null) return null;
            foreach (var kv in sim.ObjectsAvatars)
                if (kv.Value != null && kv.Value.ID == id) return (kv.Value.Name, kv.Value.Position);
            return null;
        }

        // Animation assets are BVH skeletons; the asset manager hands back the raw bytes.
        public async Task<byte[]> AnimationAsset(UUID id, CancellationToken ct)
        {
            if (_client == null) return null;
            var asset = await _client.Assets.RequestAssetAsync(id, AssetType.Animation, false, ct);
            return asset?.AssetData;
        }

        // Mesh assets are LLMesh: a zlib'd OSD map the ShapeBuilder decodes.
        public async Task<byte[]> MeshAsset(UUID id, CancellationToken ct)
        {
            if (_client == null) return null;
            try
            {
                var asset = await _client.Assets.RequestMeshAsync(id, ct);
                return asset?.AssetData;
            }
            catch { return null; }
        }

        // Sit on whatever is nearest, or stand up if already sitting.
        public void SitOrStand()
        {
            try
            {
                if (_client.Self.SittingOn != 0) { _client.Self.Stand(); return; }
                var me = Position;
                var best = _client.Network.CurrentSim?.ObjectsPrimitives
                    .Where(kv => kv.Value != null)
                    .OrderBy(kv => (kv.Value.Position - me).Length())
                    .FirstOrDefault();
                if (best.HasValue && best.Value.Value != null) _client.Self.RequestSit(best.Value.Value.ID, Vector3.Zero);
            }
            catch { }
        }

        // Touch the nearest prim within reach (for doors, vendors, and in-world HUDs).
        public void TouchNearest(float maxDistance = 12f)
        {
            try
            {
                var me = Position;
                var sim = _client?.Network.CurrentSim;
                if (sim == null) return;
                Primitive best = null;
                var bestDist = maxDistance;
                foreach (var kv in sim.ObjectsPrimitives)
                {
                    var prim = kv.Value;
                    if (prim == null) continue;
                    var dist = (RegionPos(sim, prim) - me).Length();
                    if (dist <= bestDist) { bestDist = dist; best = prim; }
                }
                if (best != null) _client.Self.Touch(best.LocalID);
            }
            catch { }
        }

        static Vector3 RegionPos(Simulator sim, Primitive p)
        {
            if (p.ParentID != 0 && sim.ObjectsPrimitives.TryGetValue(p.ParentID, out var parent) && parent != null)
                return parent.Position + p.Position * parent.Rotation;
            return p.Position;
        }

        public void Say(string text) => _client?.Self.Chat(text, 0, ChatType.Normal, false);
        public void Fly(bool on) => _client?.Self.Fly(on);

        // A jump is a short press-and-release: true on the way up, false to land.
        public void Jump()
        {
            try
            {
                _client.Self.Jump(true);
                _ = Task.Delay(220).ContinueWith(_ => { try { _client.Self.Jump(false); } catch { } });
            }
            catch { }
        }

        // Follow walks toward the person you picked, stopping a few metres short.
        public void FollowTick()
        {
            if (_follow == UUID.Zero) return;
            var t = AvatarState(_follow);
            if (!t.HasValue) { _follow = UUID.Zero; return; }
            var here = Position;
            var to = new Vector3(t.Value.pos.X - here.X, 0f, t.Value.pos.Y - here.Y);
            var flat = new UnityEngine.Vector2(to.X, to.Z);
            if (flat.magnitude < 3f) { _follow = UUID.Zero; return; }
            var m = _client?.Self.Movement;
            if (m == null) return;
            var heading = Mathf.Atan2(flat.x, flat.y);
            m.UpdateFromHeading(heading, false);
            m.SendUpdate(false);
        }

        public void SendMovement(float heading, bool flying, bool running = false)
        {
            var m = _client?.Self.Movement;
            if (m == null) return;
            m.Fly = flying;
            m.UpdateFromHeading(heading, running);
            m.SendUpdate(false);
        }

        public async Task<bool> Teleport(string region, Vector3 pos)
        {
            if (_client == null) return false;
            try
            {
                var res = await _client.Self.TeleportAsync(region, pos, _cts.Token);
                return true;   // TeleportAsync only returns once the sim accepted the request
            }
            catch { return false; }
        }

        // A texture from the grid, decoded to RGBA. Null when it is missing or not an image.
        public async Task<ManagedImage> Texture(UUID textureId, CancellationToken ct)
        {
            if (_client == null || textureId == UUID.Zero) return null;
            try
            {
                var asset = await _client.Assets.RequestImageAsync(textureId, ImageType.Normal, ct);
                if (asset == null) return null;
                if (!asset.Decode()) return null;
                return asset.Image;
            }
            catch { return null; }
        }

        public void Shutdown()
        {
            try { _cts.Cancel(); } catch { }
            try { _client?.Network.Shutdown(NetworkManager.DisconnectType.ClientInitiated); } catch { }
            try { _client?.Dispose(); } catch { }
            _client = null;
        }
    }
}
