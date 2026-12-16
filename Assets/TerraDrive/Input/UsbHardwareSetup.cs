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
    /// <summary>Calibration in the existing game panel. No JSON editing or extra executable.</summary>
    public sealed class UsbHardwareSetup : MonoBehaviour
    {
        public static UsbHardwareSetup Active { get; private set; }
        GameFlow flow;
        UsbAxesProfile working;
        UsbButtonProfile buttonProfile;
        readonly Dictionary<string, float> neutral = new();
        bool buttonsOnly, assigningButtons, saved, finished;
        int step, beganFrame;
        string message = "";
        float refreshAt;
        public static bool IsOpenFor(GameFlow owner) => Active != null && Active.flow == owner;
        public static void Begin(GameFlow owner, bool buttonsOnly = false)
        {
            if (Active != null) return;
            if (!owner.mainMenu && (owner.vehicleStop == null || owner.vehicleStop.vehicle.SpeedKph > SimulatorControls.Current.stoppedKph))
            { owner.panel.SetHelp("Перед калибровкой полностью остановите багги."); return; }
            if (!owner.mainMenu && owner.State == GameFlow.FlowState.Driving) owner.Pause();
            var setup = owner.gameObject.AddComponent<UsbHardwareSetup>();
            Active = setup; setup.flow = owner; setup.buttonsOnly = setup.assigningButtons = buttonsOnly;
            setup.working = new UsbAxesProfile(); setup.buttonProfile = new UsbButtonProfile();
            setup.beganFrame = Time.frameCount;
            SimulatorControls.Capturing = UsbHardware.Calibrating = true;
            setup.Show();
        }
        void Update()
        {
            if (flow == null || finished || Time.frameCount == beganFrame) return;
            if (!Application.isFocused) return;
            var key = Keyboard.current;
            if (key?.escapeKey.wasPressedThisFrame == true) { Close(); return; }
            if (assigningButtons && step < 13)
            {
                var button = UsbHardware.ButtonControls().FirstOrDefault(b => b.wasPressedThisFrame);
                if (button != null) CaptureButton(button);
            }
            else if (!assigningButtons && !saved && key?.enterKey.wasPressedThisFrame == true) Advance();
            if (Time.unscaledTime >= refreshAt)
            {
                refreshAt = Time.unscaledTime + .3f;
                string text = UsbHardware.Status;
                if (!assigningButtons)
                {
                    var strongest = UsbHardware.AxisControls().Select(a => (axis: a, raw: a.ReadUnprocessedValue()))
                        .Where(x => float.IsFinite(x.raw)).OrderByDescending(x => neutral.TryGetValue(x.axis.path, out var rest) ? Mathf.Abs(x.raw-rest) : 0).FirstOrDefault();
                    if (strongest.axis != null) text = strongest.axis.device.displayName + " / " + strongest.axis.displayName + ": " + strongest.raw.ToString("F3");
                }
                flow.panel.SetHelp(message + (message.Length == 0 ? "" : "\n") + text);
            }
        }
        void Show()
        {
            var options = new List<MenuOption>();
            string title, body;
            if (saved)
            {
                title = "ОБОРУДОВАНИЕ СОХРАНЕНО";
                body = "Оси и кнопки сохранены. Верните органы управления в нейтраль.";
                options.Add(new MenuOption { title = "ГОТОВО", click = Close, enabled = true });
            }
            else if (assigningButtons)
            {
                title = "КНОПКИ ОБОРУДОВАНИЯ";
                body = step < 13 ? "Нажмите: " + UsbHardware.Actions[step] : "Кнопки назначены.";
                if (step >= 8 && step < 13) options.Add(new MenuOption { title = "ПРОПУСТИТЬ ЭТУ ФУНКЦИЮ", click = Skip, enabled = true });
            }
            else
            {
                title = "КАЛИБРОВКА USB — " + (step + 1) + "/6";
                body = step switch
                {
                    0 => "Руль и джойстик — центр. Обе педали отпущены. Подтвердите.",
                    1 => "Руль — до упора ВПРАВО. Педали отпущены; джойстик — центр.",
                    2 => "Руль — центр. ГАЗ — до упора. Тормоз отпущен.",
                    3 => "ГАЗ отпущен. ТОРМОЗ — до упора. Руль/джойстик — центр.",
                    4 => "T.16000M — ВПЕРЁД (F). Педали отпущены; руль — центр.",
                    _ => "Руль/джойстик — центр. Обе педали отпущены. Сохраните."
                };
                options.Add(new MenuOption { title = "ПОДТВЕРДИТЬ ПОЛОЖЕНИЕ", click = Advance, enabled = true });
            }
            if (!saved) options.Add(new MenuOption { title = "ОТМЕНА", click = Close, enabled = true });
            flow.panel.Show(title, "", body, options.ToArray(), message, layout: MenuLayout.Buttons);
            refreshAt = 0;
        }
        void Advance()
        {
            if (saved || assigningButtons) return;
            try
            {
                if (step == 0)
                {
                    neutral.Clear();
                    foreach (var a in UsbHardware.AxisControls())
                    { float raw = a.ReadUnprocessedValue(); if (float.IsFinite(raw)) neutral[a.path] = raw; }
                    if (neutral.Count == 0) { message = "Input System не нашёл осей Joystick/Gamepad/HID. Проверьте подключение."; Show(); return; }
                }
                else if (step < 5)
                {
                    AxisControl best = null; float largest = .2f;
                    foreach (var axis in UsbHardware.AxisControls())
                    {
                        if (!neutral.TryGetValue(axis.path, out float rest)) continue;
                        float delta = axis.ReadUnprocessedValue() - rest;
                        if (!float.IsFinite(delta) || Mathf.Abs(delta) < largest || Used(axis.path, delta)) continue;
                        best = axis; largest = Mathf.Abs(delta);
                    }
                    if (best == null) { message = "Нужен ход не меньше 0,2. Двигайте только указанный орган управления и подтвердите снова."; Show(); return; }
                    var binding = UsbAxisBinding.Capture(best, neutral[best.path], best.ReadUnprocessedValue());
                    if (step == 1) working.steering = binding;
                    if (step == 2) working.throttle = binding;
                    if (step == 3) working.brake = binding;
                    if (step == 4) working.direction = binding;
                    message = "Назначено: " + best.device.displayName + " / " + best.displayName;
                }
                else
                {
                    if (!working.Valid || working.All.Any(a => !a.Connected || !float.IsFinite(a.Value) || Mathf.Abs(a.Value) > .05f))
                    { message = "Оси ещё не в нейтрали. Отпустите педали и верните руль/джойстик в центр."; Show(); return; }
                    UsbHardware.SaveAxes(working); assigningButtons = true; step = 0; message = "Оси сохранены. Теперь назначьте реальные кнопки."; Show(); return;
                }
                step++; Show();
            }
            catch (Exception e) { message = "Не удалось прочитать/сохранить ось: " + e.Message; Show(); }
        }
        bool Used(string path, float delta)
        {
            if (step > 1 && working.steering.control.path == path) return true;
            if (step > 2 && working.throttle.control.path == path)
                return step != 3 || working.throttle.travel * delta >= 0;
            if (step > 3 && working.brake.control.path == path) return true;
            return false;
        }
        void CaptureButton(ButtonControl button)
        {
            if (buttonProfile.bindings.Any(b => b?.control?.path == button.path))
            { message = "Эта кнопка уже назначена. Нажмите другую."; return; }
            buttonProfile.bindings[step] = new UsbButtonBinding { control = UsbControlAddress.From(button), button = button };
            message = "Назначено: " + button.device.displayName + " / " + button.displayName;
            step++; if (step == 13) SaveButtons(); else Show();
        }
        void Skip() { step++; if (step == 13) SaveButtons(); else Show(); }
        void SaveButtons()
        {
            try
            {
                var s = SimulatorControls.Current;
                var ids = s.AllButtons(); var used = new HashSet<int>(ids.Where(x => x > 0));
                for (int i = 0; i < 13; i++)
                    if (buttonProfile.bindings[i]?.control != null && ids[i] == 0)
                    { int id = Enumerable.Range(1, 127).First(n => !used.Contains(n)); ids[i] = id; used.Add(id); }
                s.menu = ids.Take(6).ToArray(); s.ignition = ids[6]; s.pause = ids[7];
                s.seatToggle = ids[8]; s.seatUp = ids[9]; s.seatDown = ids[10]; s.seatReset = ids[11]; s.recenter = ids[12];
                if (!s.Save(out string error)) throw new InvalidOperationException(error);
                UsbHardware.SaveButtons(buttonProfile);
                saved = true; message = "Сохранено в локальном профиле этого компьютера."; Show();
            }
            catch (Exception e) { message = e.Message; step = 0; buttonProfile = new(); Show(); }
        }
        public void Close()
        {
            if (finished) return; finished = true;
            SimulatorControls.Capturing = UsbHardware.Calibrating = false;
            UsbHardware.Reload(); Active = null;
            if (flow != null)
            {
                flow.menuInput.Configure(null); flow.menuInput.source.RetryDevice(); flow.ReturnFromHardwareSetup();
            }
            Destroy(this);
        }
        void OnDisable()
        {
            if (Active != this) return;
            SimulatorControls.Capturing = UsbHardware.Calibrating = false; Active = null;
        }
    }
}
