using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Game;
using TerraDrive.Hardware;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace TerraDrive.Input
{
    [Serializable]
    public sealed class UsbControlAddress
    {
        public string path, relativePath, product, manufacturer, serial, interfaceName;
        public static UsbControlAddress From(InputControl control) => new()
        {
            path = control.path, relativePath = control.path.Substring(control.device.path.Length),
            product = control.device.description.product ?? "", manufacturer = control.device.description.manufacturer ?? "",
            serial = control.device.description.serial ?? "", interfaceName = control.device.description.interfaceName ?? ""
        };
        public bool Matches(InputControl control)
        {
            if (control == null || !control.device.added || !control.device.enabled) return false;
            var d = control.device.description;
            return string.Equals(product ?? "", d.product ?? "", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(manufacturer ?? "", d.manufacturer ?? "", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(interfaceName ?? "", d.interfaceName ?? "", StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(serial) || string.Equals(serial, d.serial, StringComparison.Ordinal)) &&
                control.path.Substring(control.device.path.Length) == relativePath;
        }
        public T Resolve<T>() where T : InputControl
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(relativePath)) return null;
            var exact = InputSystem.FindControl(path) as T;
            if (Matches(exact)) return exact;
            T found = null;
            foreach (var device in UsbHardware.Devices())
                foreach (var c in device.allControls)
                    if (c is T candidate && Matches(candidate))
                    { if (found != null) return null; found = candidate; }
            if (found != null) path = found.path;
            return found;
        }
    }

    [Serializable]
    public sealed class UsbAxisBinding
    {
        public UsbControlAddress control = new();
        public float rest, travel;
        [NonSerialized] public AxisControl axis;
        public bool Valid => control != null && !string.IsNullOrEmpty(control.path) && float.IsFinite(rest) && float.IsFinite(travel) && Mathf.Abs(travel) >= .2f;
        public bool Connected => axis != null && axis.device.added && axis.device.enabled;
        public float Value => Connected ? Normalize(axis.ReadUnprocessedValue(), rest, travel) : float.NaN;
        // DUSTBOUND contract: signed travel carries pedal inversion; no input processors.
        public static float Normalize(float raw, float rest, float travel)
        {
            if (!float.IsFinite(raw) || !float.IsFinite(rest) || !float.IsFinite(travel) || Mathf.Abs(travel) < .0001f) return float.NaN;
            float value = (raw - rest) / travel;
            return Mathf.Sign(value) * Mathf.Clamp01((Mathf.Abs(value) - .035f) / (1f - .035f));
        }
        public static UsbAxisBinding Capture(AxisControl axis, float rest, float full) => new()
        { control = UsbControlAddress.From(axis), rest = rest, travel = full - rest, axis = axis };
    }

    [Serializable]
    public sealed class UsbAxesProfile
    {
        public int version = 1;
        public UsbAxisBinding steering = new(), throttle = new(), brake = new(), direction = new();
        public UsbAxisBinding[] All => new[] { steering, throttle, brake, direction };
        public bool Valid => version == 1 && All.All(a => a != null && a.Valid) &&
            steering.control.path != throttle.control.path && steering.control.path != brake.control.path &&
            direction.control.path != steering.control.path && direction.control.path != throttle.control.path && direction.control.path != brake.control.path &&
            (throttle.control.path != brake.control.path || throttle.travel * brake.travel < 0);
    }
    [Serializable] public sealed class UsbButtonBinding { public UsbControlAddress control; [NonSerialized] public ButtonControl button; }
    [Serializable] public sealed class UsbButtonProfile { public int version = 1; public UsbButtonBinding[] bindings = new UsbButtonBinding[13]; }

    /// <summary>One persistent logical profile; device IDs are resolved again after USB reconnects.</summary>
    public static class UsbHardware
    {
        public static readonly string[] Actions = { "Крестовина вверх", "Крестовина вниз", "Крестовина влево", "Крестовина вправо", "A — подтверждение", "B — назад", "START — двигатель", "MENU — пауза", "Кнопка регулировки посадки", "Посадка выше", "Посадка ниже", "Сброс посадки", "Центрирование взгляда" };
        static UsbAxesProfile axes;
        static UsbButtonProfile buttons;
        static string loadedProfile;
        static bool subscribed, resolve = true, ready;
        public static int Revision { get; private set; }
        public static bool Calibrating { get; internal set; }
        public static string Status { get; private set; } = "Настройте оборудование в разделе «Управление».";
        static string AxisKey => "DriveAxes" + (GameSave.ActiveProfile == "Player" ? "" : "." + GameSave.ActiveProfile);
        static string ButtonKey => "CabButtons" + (GameSave.ActiveProfile == "Player" ? "" : "." + GameSave.ActiveProfile);
        public static UsbAxesProfile Axes { get { Load(); return axes; } }
        public static UsbButtonProfile Buttons { get { Load(); return buttons; } }
        public static bool Configured => Axes != null && Axes.Valid;
        public static bool Ready { get { Sample(); return ready && !Calibrating; } }
        public static bool WheelConnected { get { Sample(); return axes != null && axes.Valid && axes.steering.Connected && axes.throttle.Connected && axes.brake.Connected; } }
        public static bool DirectionConnected { get { Sample(); return axes != null && axes.Valid && axes.direction.Connected; } }
        public static float Longitudinal { get { Sample(); return !Calibrating && axes?.direction?.Connected == true ? axes.direction.Value : float.NaN; } }
        public static bool MenuButtonsReady
        {
            get { Sample(); return buttons != null && buttons.bindings != null && buttons.bindings.Length == 13 &&
                Enumerable.Range(0, 8).All(i => buttons.bindings[i]?.button != null && buttons.bindings[i].button.device.added && buttons.bindings[i].button.device.enabled); }
        }
        public static IEnumerable<InputDevice> Devices() => InputSystem.devices.Where(d => d.added && d.enabled &&
            (d is Joystick || d is Gamepad || string.Equals(d.description.interfaceName, "HID", StringComparison.OrdinalIgnoreCase)));
        public static IEnumerable<AxisControl> AxisControls() => Devices().SelectMany(d => d.allControls).OfType<AxisControl>()
            .Where(a => a is not ButtonControl && !a.synthetic);
        public static IEnumerable<ButtonControl> ButtonControls() => Devices().SelectMany(d => d.allControls).OfType<ButtonControl>()
            .Where(b => (!b.synthetic || b.parent is DpadControl) && b.parent is not StickControl);
        static void Load()
        {
            if (!subscribed) { InputSystem.onDeviceChange += DeviceChanged; subscribed = true; }
            if (loadedProfile == GameSave.ActiveProfile) return;
            loadedProfile = GameSave.ActiveProfile; axes = null; buttons = new(); ready = false; resolve = true;
            try
            {
                if (PlayerPrefs.HasKey(AxisKey)) axes = JsonUtility.FromJson<UsbAxesProfile>(PlayerPrefs.GetString(AxisKey));
                if (PlayerPrefs.HasKey(ButtonKey)) buttons = JsonUtility.FromJson<UsbButtonProfile>(PlayerPrefs.GetString(ButtonKey));
            }
            catch (Exception) { axes = null; buttons = new(); }
            if (axes != null && !axes.Valid) axes = null;
            if (buttons == null || buttons.bindings == null || buttons.bindings.Length != 13) buttons = new();
        }
        static void DeviceChanged(InputDevice device, InputDeviceChange change)
        {
            if (change == InputDeviceChange.Added || change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected ||
                change == InputDeviceChange.Reconnected || change == InputDeviceChange.Enabled || change == InputDeviceChange.Disabled || change == InputDeviceChange.ConfigurationChanged)
            { resolve = true; ready = false; Revision++; }
        }
        public static void Sample()
        {
            Load();
            if (resolve)
            {
                if (axes != null) foreach (var a in axes.All) if (a != null) a.axis = a.control?.Resolve<AxisControl>();
                if (buttons?.bindings != null) foreach (var b in buttons.bindings) if (b != null) b.button = b.control?.Resolve<ButtonControl>();
                resolve = false;
            }
            if (axes == null || !axes.Valid) { ready = false; Status = "Откройте настройки → Управление → Калибровка оборудования."; return; }
            if (axes.All.Any(a => !a.Connected)) { ready = false; Status = "Назначенное USB-устройство отключено. Ожидание переподключения."; return; }
            var values = axes.All.Select(a => a.Value).ToArray();
            if (values.Any(x => !float.IsFinite(x))) { ready = false; Status = "Некорректное значение USB-оси."; return; }
            if (!ready && values.All(v => Mathf.Abs(v) <= .05f)) ready = true;
            Status = ready ? "Input System: оборудование готово" : "Отпустите педали, верните руль и джойстик в центр.";
        }
        public static bool TryWheel(out float steer, out float gas, out float brake)
        {
            Sample(); steer = gas = brake = 0;
            if (!ready || Calibrating) return false;
            steer = axes.steering.Value; gas = Mathf.Max(0, axes.throttle.Value); brake = Mathf.Max(0, axes.brake.Value);
            if (brake > .05f) gas = 0;
            return true;
        }
        public static Moza.MozaButtonFrame ReadButtons(long sequence, double now)
        {
            Sample(); ulong low = 0, high = 0, pressLow = 0, pressHigh = 0;
            if (Calibrating || !MenuButtonsReady) return default;
            int[] logical = SimulatorControls.Current.AllButtons();
            for (int i = 0; i < 13; i++)
            {
                var button = buttons.bindings[i]?.button;
                int n = logical[i];
                if (button == null || !button.device.added || !button.device.enabled || n <= 0 || n >= 128) continue;
                if (button.ReadUnprocessedValue() > .5f) { if (n < 64) low |= 1UL << n; else high |= 1UL << (n - 64); }
                if (button.wasPressedThisFrame) { if (n < 64) pressLow |= 1UL << n; else pressHigh |= 1UL << (n - 64); }
            }
            return new Moza.MozaButtonFrame(low, high, sequence, now, true, pressLow, pressHigh);
        }
        public static void SaveAxes(UsbAxesProfile profile)
        {
            Load(); if (profile == null || !profile.Valid) throw new ArgumentException("Некорректная калибровка осей");
            axes = profile; PlayerPrefs.SetString(AxisKey, JsonUtility.ToJson(axes)); PlayerPrefs.Save(); resolve = true; ready = false; Revision++;
        }
        public static void SaveButtons(UsbButtonProfile profile)
        {
            Load(); if (profile?.bindings == null || profile.bindings.Length != 13 || profile.bindings.Take(8).Any(x => x?.control == null)) throw new ArgumentException("Назначьте основные кнопки");
            var paths = profile.bindings.Where(x => x?.control != null).Select(x => x.control.path).ToArray();
            if (paths.Distinct().Count() != paths.Length) throw new ArgumentException("Каждому действию нужна отдельная кнопка");
            buttons = profile; PlayerPrefs.SetString(ButtonKey, JsonUtility.ToJson(buttons)); PlayerPrefs.Save(); resolve = true; Revision++;
        }
        public static void Reload() { loadedProfile = null; ready = false; Load(); }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            if (subscribed) InputSystem.onDeviceChange -= DeviceChanged;
            subscribed = false; loadedProfile = null; axes = null; buttons = null; ready = Calibrating = false; resolve = true;
        }
    }
}
