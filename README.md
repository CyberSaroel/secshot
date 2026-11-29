# СекКадр / SecShot — нативное WPF-приложение (C#, .NET Framework 4.8)

Полная миграция оригинальной Python/PyWebView-версии (`main.py`, `extractor.py`)
на нативное WPF-приложение с OpenCvSharp. Версия 1.1.0 — минималистичная сборка:
весь код приложения умещается в пять файлов, MVVM и промежуточные слои убраны.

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

Приложение — всего пять файлов, все стили и кисти темы лежат прямо в `Window.Resources`:

```
SecShot/                  — WPF-приложение (net48, x64)
  SecShot.csproj          — одна сборка, один файл проекта
  App.xaml(.cs)           — точка входа, глобальный обработчик исключений
  MainWindow.xaml         — разметка + все стили и кисти темы (Window.Resources)
  MainWindow.xaml.cs      — вся логика: разбор времени, работа с видео,
                            извлечение кадров, пауза/стоп, журнал, CLI-аргументы
SecShot.Tests/            — консольный стенд для автотестов (ProjectReference на SecShot)
dist/SecShot/             — готовая сборка win-x64 (создаётся командой publish)
```

Убраны слои `ViewModels`, `Models`, `Services`, `Helpers`, `Themes`:
MVVM, DI, `INotifyPropertyChanged`, `ICommand` и `RelayCommand` больше не используются,
UI обновляется напрямую из обработчиков `MainWindow.xaml.cs`.

## Зависимости

| Пакет | Зачем |
|---|---|
| `OpenCvSharp4` | управляемая обёртка OpenCV |
| `OpenCvSharp4.runtime.win` | нативные `OpenCvSharpExtern.dll` и `opencv_videoio_ffmpeg4130_64.dll` (x64) |

`OpenCvSharp4.WpfExtensions` не нужен — кадры выводятся в файлы, а не в WPF-элементы.
Внешний FFmpeg устанавливать не требуется: декодирование выполняет FFMPEG-бэкенд,
входящий в состав нативных библиотек OpenCV.

## Сборка

Нужен .NET SDK (проверено на 10.0.103) и .NET Framework 4.8 targeting pack.

```powershell
# Отладка
dotnet build .\SecShot\SecShot.csproj

# Готовая сборка win-x64 в .\dist\SecShot
dotnet publish .\SecShot\SecShot.csproj -c Release -r win-x64 --self-contained false -o .\dist\SecShot
```

Требуется .NET Framework 4.8 на целевой машине (для `net48`).
Релизная сборка идёт без PDB и без автономного .NET Runtime.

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
dotnet build .\SecShot.Tests\SecShot.Tests.csproj -c Release
.\SecShot.Tests\bin\Release\net48\SecShot.Tests.exe
```

Тесты получают логику приложения напрямую через `ProjectReference`.
Тестовое видео генерируется самим OpenCV (`VideoWriter`), внешний FFmpeg не нужен.

Проверяются: разбор времени, имена файлов, извлечение кадров, реальная пауза,
остановка пользователем, работа с кириллическими путями.

## Важные детали реализации

| Python (было) | C# (стало) |
|---|---|
| `cv2.imwrite(path, frame)` | `Cv2.ImEncode(".jpg", frame, out buffer)` + `File.WriteAllBytes` — работает с кириллицей |
| `cv2.putText` (обводка + текст) | `Cv2.PutText` дважды: чёрный (thickness 5), затем белый (thickness 2) |
| `time.sleep` в цикле (пауза) | `ManualResetEventSlim` (`PauseGate`), ожидание не блокирует UI |
| `threading.Event` (стоп) | `CancellationToken` + `CancellationTokenSource` |
| `webview` + JS-мост | WPF без MVVM: прямые обработчики событий в `MainWindow.xaml.cs` |
| молчаливое игнорирование ошибок времени | строгая валидация `ЧЧ:ММ:СС` с понятным сообщением |

## Требования к видео

Декодирование выполняет FFMPEG-бэкенд OpenCV (`opencv_videoio_ffmpeg4130_64.dll`),
поэтому поддерживаются mp4/avi/mkv/mov/wmv/flv/webm/m4v и т.п.
Если видео не декодируется, в журнале появится соответствующая диагностика.

---

Разработчик: Саро Багманян (CyberSaroel)
