# Terra Drive: сидячий VR и обычный режим ПК

Регулируемая посадка (F6), сохранение профиля, назначаемые кнопки MOZA, размеры кабины и подготовка рук описаны в [CockpitPresence.md](CockpitPresence.md). Исходная тряска/слежение камеры сохранены.

Настроено 31 октября 2026 года для Unity 6000.3.17f1 / URP 17.3.0 в ветке `vr-development`.

## Запуск

Открыть `Assets/Scenes/Level01_ForestValley.unity` и нажать Play. На Windows по умолчанию запускается обычный режим: исходная камера, W/S, A/D, Space и существующий геймпадный ввод.

| Действие | Управление |
|---|---|
| Включить OpenXR / вернуться на ПК | F8 в Game View |
| Обзор без гарнитуры / вернуться на ПК | F9 |
| Осмотреть кабину в режиме обзора | Удерживать правую кнопку мыши |
| Вернуть обзор в центр | F10; в настоящем VR — только после остановки багги |

Те же режимы доступны во время Play через `Tools > Terra Drive > VR > Play Mode - ...`.
На объекте `Buggy_SeatedXR` параметр `Start Mode` задаёт начальный режим. Windows оставлен в `Desktop`.
Для Windows-сборки доступны аргументы `-terra-vr`, `-terra-desktop`, `-terra-head-preview`.
Android-сборка автоматически запрашивает VR (`Start VR on Android`); аргумент `-terra-desktop` имеет приоритет.

При отсутствии настроенного Windows OpenXR runtime нативная инициализация вообще не вызывается, остаётся обычная камера с сообщением. При наличии runtime, но отсутствии готового дисплея/трекинга выполняется возврат к ПК; ожидание готовности дисплея ограничено 10 секундами после инициализации. Диагностические сообщения самого OpenXR при неисправном runtime могут появиться в журнале — они не скрываются.

VR пока использует существующий автомобильный ввод: клавиатура/геймпад для PCVR, совместимый подключённый геймпад для автономного Quest. Профили Touch включены, но управление педалями/рулём через Touch и захват руля руками не реализованы.

## Пакеты

- `com.unity.xr.openxr` **1.16.1** — версия, рекомендованная реестром Unity для установленного редактора.
- `com.unity.xr.management` **4.6.1**.
- `com.unity.xr.core-utils` **2.6.0** — XR Origin.
- `com.unity.xr.legacyinputhelpers` **2.1.13** — транзитивная зависимость Unity; старый Tracked Pose Driver не добавлялся.
- Input System **1.19.0** уже был установлен, не обновлялся; активный режим ввода остаётся Input System.
- XR Interaction Toolkit, XR Device Simulator, Meta XR SDK и плагины платформы движения не устанавливались: для сидячей камеры они не требуются.

Совместимость версий проверена через Package Manager установленного Unity и [список пакетов Unity 6.3](https://docs.unity.com/en-us/engine/6000.3/manual/packages-list/packages-all/pack-safe/com-unity-xr-openxr).
Ручной жизненный цикл соответствует [документации XR Management](https://docs.unity3d.com/Packages/com.unity.xr.management@4.6/manual/EndUser.html).

## Две платформы

Активная платформа сохранена **StandaloneWindows64**. Android Build Support, SDK/NDK/JDK уже имелись.

| Настройка | PCVR / Quest Link | Quest 3 / Android |
|---|---|---|
| Провайдер | OpenXR | OpenXR + Meta Quest Support |
| Запуск XR | Явно F8 / Start Mode / аргумент | Автоматически из компонента сцены |
| Initialize XR on Startup | Выключен | Выключен; запуском владеет компонент сцены |
| Stereo | Single Pass Instanced | Single Pass Instanced, Android Multiview |
| Профили контроллеров | Oculus Touch и Meta Quest Touch Plus | Те же |
| Рендеринг | `PCVR` / `PCVR_URP` | `Quest3 VR` / `Quest3_URP` |
| Графический API | Исходные настройки Windows сохранены | Vulkan |
| MSAA / HDR / SSAO | 4x / выключен / отсутствует | 4x / выключен / отсутствует |
| Тени | 40 м, 2 каскада, без soft shadows | 25 м, 1 каскад, без soft shadows |

Новые URP-ассеты используют Forward, SRP Batcher, не требуют Opaque Texture или Camera Depth Texture. Дополнительное освещение — Per Vertex, без дополнительных теней. Камера XR не использует постобработку. Исходный ПК-профиль Deferred/SSAO сохранён; он возвращается при выходе из VR.

Android: ARM64, IL2CPP, min API 32, target API 35, GameActivity, Landscape Left; целевое устройство Meta Quest Support — Quest 3 (`eureka`). Оптимизация задержки — Prioritize Input Polling. Экспериментальные Multiview Render Regions отключены. Это стартовые настройки, не результат профилирования гарнитуры.

Список сцен сборки теперь начинает игру с Forest Valley. SampleScene сохранена в списке отключённой, её содержимое не изменялось.

## Устройство рига

Отдельный `Prefabs/Buggy_SeatedXR.prefab` добавлен в существующую сцену. Оригинальный `Buggy_Vehicle.prefab` не менялся.

```text
Buggy_SeatedXR (VehicleXRMode)
  Vehicle seat anchor (VehicleXRSeatAnchor -> существующий Cockpit Seat)
    Motion compensation (пока единичный Transform)
      XR Origin (начальная калибровка места водителя)
        Camera offset (0 м; Device tracking origin)
          XR Camera (Input System TrackedPoseDriver)
```

Риг не является дочерним объектом Rigidbody багги, не имеет Rigidbody/коллайдеров и не пишет в физику автомобиля. Корень копирует интерполированную позу сиденья в LateUpdate и перед рендерингом. Только TrackedPoseDriver записывает локальную позу головы; поворот гарнитуры дополнительно к корню не применяется.

Привязки встроенных Input Actions: `<XRHMD>/centerEyePosition`, `<XRHMD>/centerEyeRotation`, `<XRHMD>/trackingState`. Обновление UpdateAndBeforeRender. Начальная калибровка убирает исходное смещение и yaw, сохраняя pitch/roll и дальнейшие реальные перемещения головы. В VR FOV задаёт гарнитура; искусственной тряски, изменения FOV, snap turn и перемещения персонажа нет.

Режим обзора — моноизображение и мышь, **не XR Device Simulator**. Автотест дополнительно подаёт временные синтетические события XRHMD в настоящий TrackedPoseDriver. Это проверка цепочки ввода/преобразований, а не OpenXR-сессии или стереорендеринга.

## Подготовка к 4DOF

Место для будущего компенсационного преобразования — `motionCompensationSpace`. Сейчас оно единичное, плагина и команд моторам нет. Будущий адаптер должен считывать телеметрию автомобиля отдельно от камеры. При движении физической платформы потребуется учитывать измеренную позу платформы в трекинге головы: без компенсации движение может учитываться дважды. Алгоритм компенсации и аппаратная безопасность пока не реализованы и не проверены.

## Выполненные проверки

- Компиляция Unity: без ошибок/предупреждений.
- Запуск без гарнитуры: Desktop, без активного XR loader; одна камера и один AudioListener.
- Запрос VR без установленного Windows runtime: Desktop сохранён, без ошибок/предупреждений консоли.
- Обзор и возврат к исходной камере; совпадение позы и однократное применение поворота.
- Настоящие привязки TrackedPoseDriver получили синтетическую позу XRHMD. Ошибка позиции/поворота до калибровки — 0; ошибка центра после неё менее 0,000001 м; последующее движение головы сохраняется.
- Временная тестовая клавиатура через существующий VehicleInput: W разогнал багги до 17,27 км/ч, D повернул колёса, S снизил скорость до 0,13 км/ч; A и Space сработали. Временные устройства удалены, настройки ввода восстановлены.
- Контрольный проезд исходного маршрута: PASS, 336,7 м до пересечения финиша передней осью; 79,9 с игрового времени; пик 18,1 км/ч; минимум 4 колеса на земле; боковая ошибка до 0,243 м; pitch 14,33°, roll 4,19°; FOV не изменялся. На 100 м проверены смена вида и новые профили в моноизображении редактора.
- Геометрия: 501 проверка, нет пропусков дороги и препятствий на колёсных траекториях; минимальный зазор road/Terrain 0,330 м. Геометрия и физика не редактировались.
- При первом переключении профилей в редакторе кратковременно наблюдались бирюзовые поверхности во время подготовки вариантов шейдеров. После завершения компиляции повторные снимки обоих профилей показывают корректные материалы. Проверка на Vulkan/гарнитуре ещё нужна.

Машинные результаты: `Library/VR-DesktopHeadQA.json`, `Library/VR-RouteRegression.txt`, `Library/VR-Infrastructure-QA.json`.
Снимки: `Library/KitWrightMcp/Screenshots/TerraDrive-VR-Desktop.png`, `TerraDrive-VR-HeadPreview-PCVR.png`, `TerraDrive-VR-HeadPreview-QuestProfile.png`.

## Ограничения проверки OpenXR

Обязательных ошибок в доступных проверках настроек не найдено. Остаются необязательные предложения OpenXR о новых типах PoseControl/StickControl; действующие совместимые привязки не изменены.

Android-валидатор OpenXR 1.16.1 при активной Windows имеет NullReferenceException в необязательной проверке Multiview All Passes/Dynamic Resolution: код пакета ошибочно берёт выбранную Windows-платформу. В нашей диагностике ошибка фиксируется отдельно, правила не отключаются и пакет не исправляется. Android-настройки проверены явно: Multiview Render Regions = None, Dynamic Resolution feature выключен. После переключения на Android перед первой сборкой нужно повторить штатную Project Validation.

Также штатная проверка SSAO просматривает все профили и замечает сохранённый исходный ПК-рендерер. В обоих новых VR-рендерерах список Renderer Features пуст; SSAO там нет. Удалять исходный ПК-эффект ради этого сообщения не стали.

## Проверка в университете

1. PCVR: подключить Quest Link, назначить Meta Quest Link активным OpenXR runtime в приложении Meta; запустить Forest Valley и F8. Проверить изображение обоих глаз, 6DoF, масштаб и высоту посадки, повороты/наклоны головы, взгляд назад, слышимость и центрирование F10 на стоящем автомобиле.
2. Проверить снятие/надевание гарнитуры, потерю/восстановление трекинга, повторные переключения F8, отсутствие двойного поворота и скачков камеры.
3. Android: осознанно переключить Build Profile на Android/Meta Quest (потребуется переимпорт ресурсов для Vulkan/Android), повторить OpenXR Project Validation, собрать APK и запустить на Quest 3. На этом этапе активная платформа не переключалась, APK не собирался.
4. Проверить управление подключённым геймпадом, частоту кадров, задержку, MSAA, листву/LOD, тени, загрузку GPU/CPU и память на самой гарнитуре. Single Pass Instanced/Multiview настроены, но работа обоих глаз физически не проверялась.
5. Выбрать комфортный профиль прохождения наклонов и только затем интегрировать измеренную компенсацию платформы 4DOF.

Конфигуратор `Tools > Terra Drive > VR > Configure XR Infrastructure` — инструмент первичного развёртывания, **повторно запускать для тестирования не нужно**. Он откажется пересоздавать существующий риг и не строит уровень заново.

## Изменённые файлы

Существующие: Forest Valley (только экземпляр XR-префаба и ссылка в SceneRoots), `Packages/manifest.json`, `Packages/packages-lock.json`, `ProjectSettings/EditorBuildSettings.asset`, `ProjectSettings/ProjectSettings.asset`, `ProjectSettings/QualitySettings.asset`. Unity также автоматически пересериализовал `Assets/Settings/Mobile_RPAsset.asset` с версии данных URP 12 на 13; исходные параметры разрешения, HDR, MSAA, освещения и теней сохранены. Это не конвертация материалов.

Новые: три Runtime-скрипта, два Editor-скрипта, `Prefabs/Buggy_SeatedXR.prefab`, четыре ассета Settings под этой папкой, эта документация, `Assets/XR/Loaders/OpenXRLoader.asset`, `Assets/XR/Settings/OpenXR Package Settings.asset`, `Assets/XR/Settings/XRGeneralSettingsPerBuildTarget.asset` и метафайлы Unity.

Файлы внутри `Assets/TerraDrive/VR/`:

- `Runtime/VehicleXRMode.cs` — режимы, жизненный цикл OpenXR, калибровка, переключение камер/аудио и профилей качества.
- `Runtime/VehicleXRSeatAnchor.cs` — следование за местом водителя.
- `Runtime/WindowsOpenXRRuntime.cs` — только чтение наличия Windows runtime, без изменения реестра.
- `Editor/TerraDriveXRSetup.cs` — первичная настройка и диагностика.
- `Editor/VehicleXRValidation.cs` — автоматические проверки без гарнитуры.
- `Prefabs/Buggy_SeatedXR.prefab` — отдельная конфигурация рига, без автомобиля и физики.
- `Settings/PCVR_URP.asset`, `Settings/PCVR_Renderer.asset`.
- `Settings/Quest3_URP.asset`, `Settings/Quest3_Renderer.asset`.
- `README.md`.

Собственный шейдер дороги уже содержит instancing/stereo-макросы в vertex/fragment стадии; он проверен чтением исходника и оставлен без изменений. Проверка реального стерео всё равно необходима.

Исходные сцены/ассеты, автомобильные скрипты, Input System settings и физические настройки сохранены. Предварительная копия сцены и настроек: `Library/TerraDriveBackups/VR-infrastructure-20261031/`. Коммитов, Push, Merge и переключения веток не выполнялось.

Руки водителя с IK и перехватами: [DriverHands/README.md](DriverHands/README.md).
