// Social Splat Mobile - device tuning: frame rate, heat, battery, memory and data saving.
//
// One component decides how hard the phone works. At start it picks a tier from the hardware. Then it
// watches the frame time, the phone's thermal state and the battery, and steps the render scale,
// frame-rate target and lighting quality down when the phone struggles or runs hot, and back up when
// it has been comfortable for a while. Data saver shrinks the textures asked of the gateway.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace SplatViewer.World
{
    public enum Tier { Low, Mid, High }

    public sealed class DeviceTuner : MonoBehaviour
    {
        public ViewerLighting Lighting;                 // set by Boot; its Level is stepped up and down
        public Tier Tier { get; private set; }
        public int Step { get; private set; }           // 0 = full quality for the tier, higher = throttled

        public const string DataSaverKey = "splat.datasaver";
        public const string BatterySaverKey = "splat.batterysaver";
        public static bool DataSaver
        {
            get => PlayerPrefs.GetInt(DataSaverKey, 0) == 1;
            set { PlayerPrefs.SetInt(DataSaverKey, value ? 1 : 0); ApplyData(); }
        }
        public static bool BatterySaver
        {
            get => PlayerPrefs.GetInt(BatterySaverKey, 0) == 1;
            set => PlayerPrefs.SetInt(BatterySaverKey, value ? 1 : 0);
        }

        // Render scale and fps per step. Step 0 is the tier's best; each step costs less heat.
        static readonly float[] Scale = { 1.0f, 0.85f, 0.7f, 0.58f };
        static readonly int[] Fps = { 60, 60, 45, 30 };

        readonly Queue<float> _frames = new();
        float _sum, _check, _calmSince;
        Quality _baseLevel;
        int _thermalPoll;

        void Start()
        {
            Tier = Pick();
            _baseLevel = Tier == Tier.High ? Quality.High : Tier == Tier.Mid ? Quality.Medium : Quality.Low;
            if (Lighting != null) Lighting.SetQuality(_baseLevel);
            QualitySettings.vSyncCount = 0;
            ApplyData();
            Apply();
            Screen.sleepTimeout = SleepTimeout.NeverSleep;          // the viewer is in use while it is up
        }

        // Memory, RAM and GPU class. Conservative: when in doubt, pick the lower tier.
        public static Tier Pick()
        {
            int ram = SystemInfo.systemMemorySize;                  // MB
            int cores = SystemInfo.processorCount;
            if (ram < 3500 || cores < 6) return Tier.Low;
            if (ram >= 7000 && cores >= 8) return Tier.High;
            return Tier.Mid;
        }

        void Update()
        {
            // A rolling 3 second window of frame times.
            float dt = Time.unscaledDeltaTime;
            _frames.Enqueue(dt); _sum += dt;
            while (_sum > 3f && _frames.Count > 1) _sum -= _frames.Dequeue();

            _check += dt;
            if (_check < 1f) return;
            _check = 0f;

            float avg = _sum / Mathf.Max(1, _frames.Count);
            int target = Fps[Mathf.Clamp(Step, 0, Fps.Length - 1)];
            if (BatterySaver || BatteryLow()) target = Mathf.Min(target, 30);
            bool slow = avg > 1.25f / target;                        // average frame over 25 % late
            bool hot = ThermalLevel() >= 2;                          // 2 = moderate or worse (see below)

            if ((slow || hot) && Step < Scale.Length - 1) { Step++; _calmSince = Time.unscaledTime; Apply(); }
            else if (!slow && !hot && Step > 0 && Time.unscaledTime - _calmSince > 45f)
            { Step--; _calmSince = Time.unscaledTime; Apply(); }      // comfortable for 45 s: climb back
        }

        void Apply()
        {
            int i = Mathf.Clamp(Step, 0, Scale.Length - 1);
            int fps = Fps[i];
            if (BatterySaver || BatteryLow()) fps = Mathf.Min(fps, 30);
            Application.targetFrameRate = fps;

            var urp = UniversalRenderPipeline.asset;
            if (urp != null) urp.renderScale = Scale[i] * (Tier == Tier.Low ? 0.85f : 1f);

            if (Lighting != null)
            {
                // Throttled steps shed the most expensive lighting first.
                var q = Step >= 2 ? Quality.Low : Step == 1 && _baseLevel == Quality.High ? Quality.Medium : _baseLevel;
                if (Lighting.Level != q) Lighting.SetQuality(q);
            }
            Debug.Log($"Social Splat Mobile: tuner tier={Tier} step={Step} fps={fps} scale={Scale[i]:0.00}");
        }

        static bool BatteryLow() =>
            SystemInfo.batteryStatus == BatteryStatus.Discharging && SystemInfo.batteryLevel >= 0f && SystemInfo.batteryLevel < 0.15f;

        // Android's PowerManager thermal status: 0 none, 1 light, 2 moderate, 3 severe, 4+ critical. API 29+.
        // Polled every few seconds; returns 0 off Android or on older phones.
        int ThermalLevel()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (++_thermalPoll % 3 != 1) return _lastThermal;
            try
            {
                using var act = new AndroidJavaClass("com.unity3d.player.UnityPlayer").GetStatic<AndroidJavaObject>("currentActivity");
                using var pm = act.Call<AndroidJavaObject>("getSystemService", "power");
                _lastThermal = pm.Call<int>("getCurrentThermalStatus");
            }
            catch { _lastThermal = 0; }
            return _lastThermal;
#else
            return 0;
#endif
        }
#if UNITY_ANDROID && !UNITY_EDITOR
        int _lastThermal;
#endif

        // Memory: drop what can be re-fetched, and let the texture cache shrink.
        void OnEnable() { Application.lowMemory += OnLowMemory; }
        void OnDisable() { Application.lowMemory -= OnLowMemory; }
        void OnLowMemory()
        {
            Debug.LogWarning("Social Splat Mobile: low memory, trimming caches.");
            var proxy = FindAnyObjectByType<TextureProxy>();
            if (proxy != null) proxy.Trim();
            Resources.UnloadUnusedAssets();
            if (Step < Scale.Length - 1) { Step++; Apply(); }
        }

        // Data saver: halve every texture size asked of the gateway, and keep the cache small.
        static void ApplyData()
        {
            TextureProxy.SizeScale = DataSaver ? 0.5f : 1f;
        }
    }
}
