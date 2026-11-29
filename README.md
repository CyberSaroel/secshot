# СекКадр / SecShot — нативное WPF-приложение (C#, .NET Framework 4.8)

Полная миграция оригинальной Python/PyWebView-версии (`main.py`, `extractor.py`)
на нативное WPF-приложение с MVVM и OpenCvSharp.

## Скриншот

![СекКадр](docs/screenshot.png)

## Возможности

- Извлечение **одного кадра на каждую целую секунду** видео (начало и конец диапазона включительно).
- Имена файлов `ЧЧ-ММ-СС.jpg` (двоеточие в Windows запрещено).
- **Временная метка** на самом кадре в левом нижнем углу: чёрная обводка + белый текст,
  формат `ЧЧ:ММ:СС-ЧЧ:ММ:СС` (HersheySimplex, scale 0.9).
- **Пауза / Продолжить / Стоп** — обработка идёт в фоновом потоке, UI не блокируется.
- Поддержка **кириллических путей** к видео и к папке сохранения
  (кадр кодируется в память и пишется через `File.WriteAllBytes`; при невозможности
  открыть видео по не-ASCII пути используется временная ASCII-копия, которая удаляется в `finally`).
- Тёмная тема (чёрный фон, жёлтый акцент, бирюзовый текст, маджента-разделители).
- **Полностью адаптивный интерфейс без полос прокрутки**: весь макет обёрнут в `Viewbox Stretch="Uniform"`, поэтому он целиком масштабируется под любой размер окна — от 420x360 до 1600x1000 и выше.
- Журнал работы в интерфейсе и в файле `app.log` рядом с программой.

## Структура решения

```
SecShot/                  — WPF-приложение (net48)
  App.xaml(.cs)           — точка входа, глобальный обработчик исключений
  MainWindow.xaml(.cs)    — только разметка и адаптивная вёрстка; логики нет
  Themes/                 — Colors.xaml, Controls.xaml, MainTheme.xaml
  Models/                 — ExtractionSettings, ExtractionProgress, ExtractionResult
  Services/               — FileService, VideoService, VideoOpenResult,
                           TimestampService, FrameExtractor, ExtractionControl, DialogService
  ViewModels/             — MainViewModel (MVVM), Helpers/ (TimeConverter, RelayCommand,
                           ObservableObject)
SecShot.Tests/            — консольный стенд для автотестов (без GUI)
dist/SecShot/             — готовая сборка win-x64 (создаётся командой publish)
```

## Сборка

Нужен .NET SDK (проверено на 10.0.103) и .NET Framework 4.8 targeting pack.

```powershell
# Отладка
dotnet build .\SecShot\SecShot.csproj

# Готовая сборка win-x64 в .\dist\SecShot
dotnet publish .\SecShot\SecShot.csproj -c Release -r win-x64 --self-contained false -o .\dist\SecShot
```

Требуется .NET Framework 4.8 на целевой машине (для `net48`).

## Запуск

```powershell
.\dist\SecShot\SecShot.exe
```

### Пакетный / автоматический запуск (необязательно)

```
SecShot.exe --video "C:\путь\к\видео.mp4" --output "C:\путь\к\папке" --start 00:00:00 --end 00:00:30 --autorun
```

- `--video` — путь к видеофайлу;
- `--output` — папка для кадров;
- `--start` / `--end` — границы диапазона в формате `ЧЧ:ММ:СС`;
- `--autorun` — запустить обработку сразу, без нажатия «Старт».

## Автотесты

```powershell
dotnet build .\SecShot.Tests\SecShot.Tests.csproj
.\SecShot.Tests\bin\Debug\net48\SecShot.Tests.exe "C:\путь\к\видео.mp4" "C:\путь\к\папке"
```

Проверяются: разбор времени, имена файлов, извлечение кадров, реальная пауза,
остановка пользователем.

## Важные детали реализации

| Python (было) | C# (стало) |
|---|---|
| `cv2.imwrite(path, frame)` | `Cv2.ImEncode(".jpg", frame, out buffer)` + `File.WriteAllBytes` — работает с кириллицей |
| `cv2.putText` (обводка + текст) | `Cv2.PutText` дважды: чёрный (thickness 5), затем белый (thickness 2) |
| `time.sleep` в цикле (пауза) | `ManualResetEventSlim` (`ExtractionControl`), ожидание не блокирует UI |
| `threading.Event` (стоп) | `CancellationToken` + `CancellationTokenSource` |
| `webview` + JS-мост | WPF + MVVM (`INotifyPropertyChanged`, `ICommand`) |
| молчаливое игнорирование ошибок времени | строгая валидация `ЧЧ:ММ:СС` с понятным сообщением |

## Требования к видео

Декодирование выполняет FFMPEG-бэкенд OpenCV (`opencv_videoio_ffmpeg4130_64.dll`),
поэтому поддерживаются mp4/avi/mkv/mov/wmv/flv/webm/m4v и т.п.
Если видео не декодируется, в журнале появится соответствующая диагностика.

---

Разработчик: Саро Багманян (CyberSaroel)
