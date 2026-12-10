// Splat Viewer - the Second Life protocol side, isolated behind one small bridge.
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

        public static IlSession Create() => new IlSession();

        public void Configure(string channel, string version, string versionId)
        {
            _client ??= new GridClient();
        }

        // Login: the ticket comes from the gateway (token_type/token); everything else is Linden Lab's.
        public async Task<LoginResult> LoginAsync(Ticket ticket, string first, string last, string password,
                                                  string mac, TimeSpan timeout)
        {
            var r = new LoginResult { LoginServer = ticket.LoginUri };
            _client ??= new GridClient();

            var p = _client.Network.DefaultLoginParams(first, last, password, Release.Channel, Release.Version);
            p.URI = ticket.LoginUri;
            p.Start = "last";
            p.Platform = "Android";
            p.PlatformVersion = UnityEngine.SystemInfo.operatingSystem ?? "Android";
            p.MAC = mac;                                   // the device's own MAC (Policy 2.c)
            p.UserAgent = $"SplatViewer/{Release.Version} ({Release.VersionId})";
            p.AgreeToTos = true;
            p.Options.Add($"token_type={ticket.TokenType}");
            p.Options.Add($"token={ticket.Token}");

            var done = new TaskCompletionSource<bool>();
            void OnProgress(object _, LoginProgressEventArgs e)
            {
                if (e.Status == LoginStatus.Success) done.TrySetResult(true);
                else if (e.Status == LoginStatus.Failed) done.TrySetResult(false);
            }
            _client.Network.LoginProgress += OnProgress;
            try
            {
                _client.Network.BeginLogin(p);
                var finished = await Task.WhenAny(done.Task, Task.Delay(timeout));
                r.Ok = finished == done.Task && done.Task.Result;
                r.Message = _client.Network.LoginMessage ?? "";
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
            _client.Objects.AvatarUpdate += (_, e) => AvatarAppeared?.Invoke(e.Avatar.ID);
            _client.Objects.KillObject += (_, e) => Removed(e.ObjectLocalID);
            _client.Avatars.AvatarAppearance += OnAppearance;
            _client.Objects.AvatarUpdate += (_, e) => AnimationsChanged(e.Avatar);
            _client.Avatars.AvatarAnimation += (_, e) => Animations?.Invoke(e.AvatarID, e.Animations);
        }

        // Every avatar update carries the animation list the sim is playing for that avatar.
        void AnimationsChanged(LibreMetaverse.Avatar av)
        {
            if (av == null || av.Animations == null) return;
            Animations?.Invoke(av.ID, av.Animations);
        }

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
        public Vector3 Position => _client?.Self.SimPosition ?? Vector3.Zero;
        public UUID AgentId => _client?.Self.AgentID ?? UUID.Zero;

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

        public void Say(string text) => _client?.Self.Chat(text, 0, ChatType.Normal, false);
        public void Fly(bool on) => _client?.Self.Fly(on);

        public void SendMovement(float heading, bool flying)
        {
            var m = _client?.Self.Movement;
            if (m == null) return;
            m.Fly = flying;
            m.UpdateFromHeading(heading, false);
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
