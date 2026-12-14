using System;
using System.Globalization;
using TerraDrive.Game;
using TerraDrive.Input.Moza;
using UnityEngine;

namespace TerraDrive.Hardware
{
    // Operator-only overlay inside the ordinary executable. Ordinary menus are not edited.
    [DefaultExecutionOrder(700)]
    public sealed class HardwareCommissioning : MonoBehaviour
    {
        internal static HardwareCommissioning Active { get; private set; }
        internal bool MotionTrialAuthorized => running == 2 && HoldFresh && station != null && station.SafeTrialContext &&
            station.TrialReceiverAvailable && Time.realtimeSinceStartupAsDouble-started < 8;
        UniversityStation station;
        int selected = 2, running;
        bool offer;
        TerraDrive.VR.VehicleXRMode.ViewMode returnView;
        bool capturedView;
        internal void ShowOffer() { offer = true; }
        void EnterSetup()
        {
            offer = false; station.BeginSetup();
            if (station.Flow?.view != null)
            {
                returnView = station.Flow.view.DesiredViewForTransfer; capturedView = true;
                station.Flow.view.RequestMode(TerraDrive.VR.VehicleXRMode.ViewMode.Desktop);
            }
        }
        void ReturnToGame()
        {
            Stop("Операторский режим завершён."); offer = false; station.EndSetup();
            var flow = station.Flow;
            if (flow != null)
            {
                if (capturedView) flow.view.RequestMode(returnView);
                if (flow.mainMenu) flow.ShowMain();
                else
                {
                    flow.Pause();
                    foreach (var option in flow.panel.Options)
                        if (option.title.Contains("ГЛАВНОЕ")) { option.click(); break; }
                }
            }
            Destroy(this);
        }
        bool prepared, needsRelease, advanced;
        double heldAt = -100, started;
        string configurationHash, message = "Выходы выключены. Сначала прочитайте условия проверки.";
        Vector2 scroll;
        readonly StationTestReceipt[] evidence = { new StationTestReceipt(), new StationTestReceipt() };
        long baselineWrites;
        double observedSeconds;
        bool sawNonzero;
        readonly System.Collections.Generic.Dictionary<string,string> numbers = new();
        bool HoldFresh => Time.realtimeSinceStartupAsDouble - heldAt < .15 && Application.isFocused;
        string strength = ".01";
        void Awake() { Active = this; station = UniversityStation.Active; strength = UniversityStation.Profile.forceFeedback.maximumFraction.ToString(CultureInfo.InvariantCulture); }
        void Update()
        {
            if (running == 0) return;
            bool good = HoldFresh && station.SafeTrialContext && Time.realtimeSinceStartupAsDouble-started < 8 &&
                (running != 2 || station.TrialReceiverAvailable) &&
                configurationHash == UniversityStation.ApprovalStore.ConfigurationHash(running == 2);
            if (!good) { Stop("Проверка остановлена: отпускание кнопки, 8 секунд, скорость >3 км/ч или защитное условие.", HoldFresh && station.SafeTrialContext && Time.realtimeSinceStartupAsDouble-started >= 8); return; }
            long writes = running == 1 ? station.Feedback.SuccessfulWrites : station.Motion.Packets;
            sawNonzero |= running == 1 ? station.Feedback.NonzeroWrites > 0 :
                station.Motion.LastOutput.Pitch != 0 || station.Motion.LastOutput.Roll != 0 ||
                station.Motion.LastOutput.Surge != 0 || station.Motion.LastOutput.Sway != 0 ||
                station.Motion.LastOutput.Yaw != 0 || station.Motion.LastOutput.Heave != 0;
            observedSeconds = Time.realtimeSinceStartupAsDouble - started;
            if (running == 1 && !station.Feedback.Armed || running == 2 && !station.Motion.Running)
                Stop("Выход отключился. Проверьте диагностику; допуск не сохранён.");
        }
        void LateUpdate()
        {
            // Prevent the invisible game buttons behind this explicit operator window from receiving mouse clicks.
            if ((offer || UniversityStation.SetupMode) && station?.Flow?.panel != null) station.Flow.panel.gameObject.SetActive(false);
        }
        void OnApplicationFocus(bool focus) { if (!focus) Stop("Потерян фокус — выходы выключены."); }
        void OnDisable() { Stop("Операторский режим закрыт."); if (Active == this) Active = null; }
        void OnApplicationQuit() => Stop("Выход из приложения.");
        void Stop(string reason, bool expected = false)
        {
            if (running != 0)
            {
                long writes = running == 1 ? station.Feedback.SuccessfulWrites : station.Motion.Packets;
                bool completed = expected && sawNonzero && observedSeconds >= .5 && writes-baselineWrites > 1;
                var record = evidence[running-1];
                station.Feedback?.Disarm(); station.Motion?.StopOutput();
                bool stopped = station.Feedback?.Armed != true && (station.Motion == null || station.Motion.SessionClosed);
                if (completed && stopped)
                {
                    record.successfulTrials++; record.stopsObserved++; record.writes += writes-baselineWrites;
                    record.activeSeconds += observedSeconds;
                    // Evidence is bound to the exact parameters used, never a later edited draft.
                    record.configurationHash = configurationHash;
                }
                UniversityStation.Note($"Operator trial ended: {reason} writes={writes-baselineWrites}, duration={observedSeconds:F2}, nonzero={sawNonzero}, stopped={stopped}");
            }
            running = 0; needsRelease = true; message = reason;
        }
        void Hold()
        {
            heldAt = Time.realtimeSinceStartupAsDouble;
            if (running != 0 || needsRelease) return;
            var profile = UniversityStation.Profile;
            if (selected == 1 && !ForceFeedbackPolicy.GameOutputEnabled) { message = ForceFeedbackPolicy.Reason; return; }
            if (!prepared) { message = "Сначала оператор должен подтвердить подготовку стенда и аварийный останов."; return; }
            if (!station.CanStartTrial) { message = "Нужны активный заезд, физические MOZA+T.16000M, неподвижное N, центр руля/джойстика, отпущенные педали и фокус."; return; }
            float maximum = profile.forceFeedback.maximumFraction;
            if (selected == 1 && (!float.TryParse(strength.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out maximum) ||
                !float.IsFinite(maximum) || maximum <= 0 || maximum > .1f))
            { message = "Введите согласованную оператором долю FFB >0 и <=0.10. Это не Н·м и не рекомендация силы."; return; }
            if (selected == 1) profile.forceFeedback.maximumFraction = maximum;
            if (selected == 2 && (!StationChannelProcessor.Valid(profile.motion.channels) || !station.PrepareReceiver() ||
                string.IsNullOrWhiteSpace(profile.motion.controller) || string.IsNullOrWhiteSpace(profile.motion.profile) ||
                string.IsNullOrWhiteSpace(profile.motion.softwareVersion)))
            { message = "Для X-DOF нужны один обнаруженный процесс, версия, действительный контроллер/профиль и валидные каналы."; return; }
            station.Feedback?.Disarm(); station.Motion?.StopOutput();
            running = selected; started = heldAt; observedSeconds = 0; sawNonzero = false;
            configurationHash = UniversityStation.ApprovalStore.ConfigurationHash(selected == 2);
            if (evidence[selected-1].configurationHash != configurationHash)
                evidence[selected-1] = new StationTestReceipt { operatorName = evidence[selected-1].operatorName };
            bool ok;
            if (selected == 1) ok = station.Feedback != null && station.Feedback.ArmAfterBenchApproval(maximum, profile.forceFeedback.invertPolarity);
            else { station.Motion.outputChannels = profile.motion.channels; ok = station.Motion.StartOperatorTrial(); }
            baselineWrites = selected == 1 ? station.Feedback?.SuccessfulWrites ?? 0 : station.Motion?.Packets ?? 0;
            if (!ok) { running = 0; needsRelease = true; message = "Старт заблокирован: " + (selected == 1 ? station.Feedback?.LastStopReason : station.Motion?.Status); }
            else { message = "ПРОБНЫЙ ВЫХОД ВКЛЮЧЁН ТОЛЬКО ПОКА УДЕРЖИВАЕТСЯ КНОПКА (до 8 с / 3 км/ч)."; UniversityStation.Note("Explicit operator hold trial: " + selected); }
        }
        void OnGUI()
        {
            if (offer && station != null)
            {
                GUI.depth = -1000; GUI.skin.label.wordWrap = true; GUI.skin.button.wordWrap = true;
                GUILayout.BeginArea(new Rect(Screen.width*.15f, Screen.height*.2f, Screen.width*.7f, Screen.height*.6f), GUI.skin.box);
                GUILayout.Label("Terra Drive — динамическая платформа");
                GUILayout.Label("Обнаружено оборудование стенда. Для платформы ещё нет действительного допуска на этом ПК. Выход выключен. Force Feedback полностью отключён; обычное управление MOZA сохранено.");
                if (GUILayout.Button("Ответственный оператор: открыть первоначальную проверку платформы", GUILayout.Height(55))) EnterSetup();
                if (GUILayout.Button("Продолжить игру без платформы", GUILayout.Height(45))) ReturnToGame();
                GUILayout.EndArea(); return;
            }
            if (!UniversityStation.SetupMode || station == null) return;
            if (UniversityStation.Profile == null)
            {
                GUI.Box(new Rect(20,20,Screen.width-40,120), "Аппаратная конфигурация заблокирована. Проверьте Player.log и исходный JSON. Выход платформы выключен.");
                return;
            }
            GUI.skin.label.wordWrap = true; GUI.skin.button.wordWrap = true;
            GUI.depth = -1000;
            var area = new Rect(10, 10, Screen.width-20, Screen.height-20);
            GUI.Box(area, "Terra Drive — первоначальная проверка оборудования (только оператор)");
            GUILayout.BeginArea(new Rect(25, 40, Screen.width-50, Screen.height-60));
            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.Label("Первоначальная проверка платформы в обычном EXE. Pit House и X-DOF не перенастраиваются. FFB полностью отключён.");
            GUILayout.Label("Сначала установите по документации стенда допустимые параметры, направления, работу аварийного останова и watchdog. Не считайте значения по умолчанию безопасными.");
            GUILayout.Label("Игровой тест не подтверждает датчиками движение приводов. Ни один флажок в JSON не включает выход.");
            if (UniversityStation.ApprovalStore.Error != null) GUILayout.Label("Конфигурация / допуск заблокированы: " + UniversityStation.ApprovalStore.Error);
            var flow = station.Flow; var profile = UniversityStation.Profile;
            if (flow != null)
            {
                GUILayout.Label("Сцена: " + flow.gameObject.scene.name + " / " + flow.State + " | " + flow.menuInput.source.CommandGate);
                if (flow.mainMenu && GUILayout.Button("1. Загрузить существующий старт Лесной долины (без включения выходов)")) flow.ChooseLevel(0);
                if (!flow.mainMenu && GUILayout.Button(flow.State == GameFlow.FlowState.Paused ? "Продолжить после устранения причины" : "Пауза / снять аппаратные выходы"))
                { Stop("Пауза оператора.", true); if (flow.State == GameFlow.FlowState.Paused) flow.Resume(); else flow.Pause(); }
            }
            GUILayout.Label("2. Оператор: " + (Application.isFocused ? "окно активно" : "окно не в фокусе"));
            GUI.enabled = running == 0;
            GUILayout.Label("Единственный физический выход: платформа X-DOF. Force Feedback отключён и не может быть разрешён настройками.");
            var record = evidence[selected-1];
            record.operatorName = Field("Ответственный за стенд", record.operatorName);
            prepared = GUILayout.Toggle(prepared, "Я — ответственный оператор; стенд подготовлен по его процедуре, допустимые параметры известны, аварийное отключение доступно и проверено.");
            if (ForceFeedbackPolicy.GameOutputEnabled)
            {
                strength = Field("FFB: согласованная доля силы (0 < значение <= 0.10)", strength);
                profile.forceFeedback.maximumFraction = float.TryParse(strength.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var draftMaximum) ? draftMaximum : float.NaN;
                profile.forceFeedback.invertPolarity = GUILayout.Toggle(profile.forceFeedback.invertPolarity, "FFB: инвертировать направление");
            }
            if (selected == 2)
            {
                if (GUILayout.Button("Найти X-DOF и прочитать версию (только чтение)"))
                { message = station.PrepareReceiver() ? "Найден " + profile.motion.receiverProcessName : "Не найден один однозначный X-DOF. Укажите точное имя процесса ниже."; }
                profile.motion.receiverProcessName = Field("Процесс X-DOF без .exe (пусто — автопоиск)", profile.motion.receiverProcessName);
                profile.motion.softwareVersion = Field("Версия X-DOF", profile.motion.softwareVersion);
                profile.motion.controller = Field("Фактический контроллер / модель", profile.motion.controller);
                profile.motion.profile = Field("Существующий профиль X-DOF и выбранный режим", profile.motion.profile);
                GUILayout.Label("Карта: 2DOFMemoryDataGrabber. COM-порт обслуживает X-DOF; игра его не меняет.");
                advanced = GUILayout.Toggle(advanced, "Показать соответствие каналов и дополнительные ограничения (0 — дополнительная обработка выключена)");
                if (advanced)
                {
                    GUILayout.Label("Выходы 1..6. source = Pitch/Roll/Yaw/Surge/Sway/Heave; отрицательный scale меняет знак. Единицы выхода определяет существующий профиль X-DOF.");
                    var channels = profile.motion.channels;
                    bool shape = channels != null && channels.Length == 6 && Array.TrueForAll(channels, c => c != null);
                    if (!shape && GUILayout.Button("Восстановить шесть исходных соответствий БЕЗ допуска"))
                    { profile.motion.channels = StationChannel.Legacy(); numbers.Clear(); }
                    for (int i = 0; shape && i < 6; i++)
                    {
                        var c = channels[i]; GUILayout.BeginHorizontal(); GUILayout.Label((i+1).ToString(), GUILayout.Width(20));
                        c.source = GUILayout.TextField(c.source ?? "", GUILayout.Width(90));
                        c.scale = Number(i+"scale", "scale", c.scale); c.offset = Number(i+"offset", "offset", c.offset);
                        c.absoluteLimit = Number(i+"limit", "limit", c.absoluteLimit); c.smoothingSeconds = Number(i+"smooth", "smooth(s)", c.smoothingSeconds);
                        c.slewPerSecond = Number(i+"rate", "rate/s", c.slewPerSecond); GUILayout.EndHorizontal();
                    }
                }
            }
            if (GUILayout.Button("Сохранить параметры БЕЗ выдачи допуска"))
            {
                try { station.SaveDraft(); message = "Параметры сохранены. Изменённые параметры требуют новой проверки; физический допуск не выдан."; }
                catch (Exception e) { message = "Не сохранено: " + e.Message; }
            }
            GUI.enabled = true;
            GUILayout.Space(10);
            bool held = GUILayout.RepeatButton("3. УДЕРЖИВАТЬ МЫШЬЮ: контролируемый тест выбранного выхода. Отпустить = СТОП", GUILayout.Height(48));
            if (Event.current.type == EventType.Repaint)
            {
                if (held) Hold();
                else { heldAt = -100; if (running != 0) Stop("Кнопка отпущена — выход выключен.", true); needsRelease = false; }
            }
            if (Event.current.type == EventType.MouseUp && Event.current.button == 0)
            { heldAt = -100; if (running != 0) Stop("Кнопка отпущена — выход выключен.", true); needsRelease = false; }
            GUILayout.Label(message);
            GUILayout.Label("Подтверждённых программных проб: " + record.successfulTrials + "; остановок: " + record.stopsObserved + "; записей: " + record.writes);
            GUI.enabled = running == 0;
            record.movementObservation = Field("4. Что физически наблюдалось: порядок, направления, единицы и реакция платформы", record.movementObservation);
            record.stopObservation = Field("Что наблюдалось физически при отпускании кнопки, паузе и прекращении обмена", record.stopObservation);
            record.externalSafetyObservation = Field("По какой процедуре проверены пределы, watchdog, нейтраль и аппаратный останов; результат", record.externalSafetyObservation);
            if (GUILayout.Button("5. Оператор подтверждает успешную физическую проверку и сохраняет допуск этого выхода"))
            {
                try
                {
                    if (record.configurationHash != UniversityStation.ApprovalStore.ConfigurationHash(selected == 2))
                        throw new InvalidOperationException("Параметры изменились после пробы. Повторите тест с этими параметрами.");
                    if (!prepared) throw new InvalidOperationException("Подготовка стенда не подтверждена.");
                    UniversityStation.ApprovalStore.Approve(selected == 2, record, selected == 2 ? station.ReceiverFingerprint : "");
                    message = "Допуск платформы сохранён для этого ПК. Нажмите «Вернуться в главное меню». Следующие запуски — только обычный Terra Drive.exe.";
                    UniversityStation.Note("Operator saved verified receipt for " + selected);
                }
                catch (Exception e) { message = "НЕ СОХРАНЕНО: " + e.Message; }
            }
            if (GUILayout.Button("Отозвать сохранённый допуск выбранного выхода"))
            {
                try { UniversityStation.ApprovalStore.Revoke(selected == 2); message = "Допуск отозван. Обычный запуск не включит этот выход до новой проверки."; }
                catch (Exception e) { message = "Не удалось сохранить отзыв на диск: " + e.Message; }
            }
            GUI.enabled = true;
            GUILayout.Label("Конфигурация: " + UniversityStation.ApprovalStore.ConfigurationPath);
            GUILayout.Label("Результаты: " + UniversityStation.ApprovalStore.ReceiptPath);
            if (GUILayout.Button("Вернуться в главное меню (выход платформы остановить)")) ReturnToGame();
            GUILayout.EndScrollView(); GUILayout.EndArea();
        }
        static string Field(string label, string value) { GUILayout.Label(label); return GUILayout.TextField(value ?? ""); }
        float Number(string key, string label, float value)
        {
            GUILayout.Label(label);
            if (!numbers.TryGetValue(key, out string typed)) typed = value.ToString("G7", CultureInfo.InvariantCulture);
            typed = GUILayout.TextField(typed, GUILayout.Width(65)); numbers[key] = typed;
            return float.TryParse(typed.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ? parsed : float.NaN;
        }
    }
}
