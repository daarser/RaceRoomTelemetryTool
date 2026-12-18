using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using RaceRoomTelemetry.Cli.Export;
using RaceRoomTelemetry.Cli.Storage;
using RaceRoomTelemetry.Cli.Telemetry;

namespace RaceRoomTelemetry.App;

internal sealed class MainWindow : Window
{
    private readonly string _databasePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RaceRoomTelemetryTool",
        "telemetry.db");
    private readonly AppSettings _settings;
    private readonly CheckBox _autoStart = new() { Content = "Grabar automáticamente al abrir" };
    private readonly ComboBox _sampleFrequency = new()
    {
        ItemsSource = new[] { "20 Hz", "50 Hz" },
        MinWidth = 100
    };
    private readonly TextBox _exportDirectory = new() { MinWidth = 360 };
    private readonly TextBox _carFilter = new() { PlaceholderText = "Filtrar por coche" };
    private readonly TreeView _sessionsTree = new();
    private readonly Button _startButton = new() { Content = "Iniciar grabación" };
    private readonly Button _stopButton = new() { Content = "Parar grabación", IsEnabled = false };
    private readonly Button _exportButton = new() { Content = "Exportar stint(s)", IsEnabled = false };
    private readonly TextBlock _status = new() { Text = "Listo" };
    private CancellationTokenSource? _recordingCancellation;
    private bool _closingAfterRecording;

    public MainWindow()
    {
        _settings = AppSettings.Load();
        Title = "RaceRoom Telemetry Tool";
        Width = 900;
        Height = 650;
        MinWidth = 640;
        MinHeight = 480;
        Content = CreateLayout();

        _autoStart.IsChecked = _settings.AutoStartRecording;
        _sampleFrequency.SelectedItem = $"{_settings.SampleFrequencyHz} Hz";
        if (_sampleFrequency.SelectedItem is null)
        {
            _settings.SampleFrequencyHz = 50;
            _sampleFrequency.SelectedItem = "50 Hz";
        }

        _exportDirectory.Text = _settings.ExportDirectory;
        _autoStart.IsCheckedChanged += (_, _) =>
        {
            _settings.AutoStartRecording = _autoStart.IsChecked == true;
            SaveSettings();
        };
        _sampleFrequency.SelectionChanged += (_, _) =>
        {
            if (TryGetSampleFrequency(out var frequency))
            {
                _settings.SampleFrequencyHz = frequency;
                SaveSettings();
            }
        };
        _exportDirectory.LostFocus += (_, _) => SaveExportDirectory();
        _carFilter.TextChanged += async (_, _) => await LoadSessionsAsync();
        _sessionsTree.SelectionChanged += (_, args) =>
        {
            _exportButton.IsEnabled = args.AddedItems.Count > 0;
        };
        _startButton.Click += async (_, _) => await StartRecordingAsync();
        _stopButton.Click += (_, _) => _recordingCancellation?.Cancel();
        _exportButton.Click += async (_, _) => await ExportSelectedAsync();
        Opened += async (_, _) =>
        {
            await LoadSessionsAsync();
            if (_settings.AutoStartRecording)
            {
                await StartRecordingAsync();
            }
        };
        Closing += OnClosing;
    }

    private Control CreateLayout()
    {
        var root = new Grid
        {
            Margin = new Thickness(12),
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto)
            }
        };

        var recordingControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                _startButton,
                _stopButton,
                _autoStart,
                new TextBlock { Text = "Frecuencia:", VerticalAlignment = VerticalAlignment.Center },
                _sampleFrequency
            }
        };
        root.Children.Add(recordingControls);
        Grid.SetRow(recordingControls, 0);

        var exportControls = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto)
            },
            Margin = new Thickness(0, 10, 0, 8)
        };
        var exportLabel = new TextBlock
        {
            Text = "Carpeta MoTeC:",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        var browseButton = new Button { Content = "Seleccionar..." };
        browseButton.Click += async (_, _) => await SelectExportDirectoryAsync();
        Grid.SetColumn(_exportDirectory, 1);
        Grid.SetColumn(browseButton, 2);
        Grid.SetColumn(_exportButton, 3);
        exportControls.Children.Add(exportLabel);
        exportControls.Children.Add(_exportDirectory);
        exportControls.Children.Add(browseButton);
        exportControls.Children.Add(_exportButton);
        root.Children.Add(exportControls);
        Grid.SetRow(exportControls, 1);

        var filterPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 0, 0, 8),
            Children =
            {
                new TextBlock { Text = "Sesiones", VerticalAlignment = VerticalAlignment.Center },
                _carFilter
            }
        };
        root.Children.Add(filterPanel);
        Grid.SetRow(filterPanel, 2);

        root.Children.Add(_sessionsTree);
        Grid.SetRow(_sessionsTree, 3);

        _status.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(_status);
        Grid.SetRow(_status, 4);
        return root;
    }

    private async Task StartRecordingAsync()
    {
        if (!OperatingSystem.IsWindows())
        {
            _status.Text = "La grabación requiere Windows y RaceRoom en ejecución.";
            return;
        }

        if (_recordingCancellation is not null)
        {
            return;
        }

        _recordingCancellation = new CancellationTokenSource();
        SetRecordingState(true);
        _status.Text = "Esperando sesión activa y salida de boxes...";
        try
        {
            await TelemetryRecorder.RecordAsync(
                _databasePath,
                _settings.SampleFrequencyHz,
                _recordingCancellation.Token,
                message => _status.Text = message,
                () => Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = ReloadSessionsAfterStintAsync()));
        }
        catch (OperationCanceledException) when (_recordingCancellation.IsCancellationRequested)
        {
            _status.Text = "Grabación detenida.";
        }
        catch (Exception exception)
        {
            _status.Text = $"Error al grabar: {exception.Message}";
        }
        finally
        {
            _recordingCancellation.Dispose();
            _recordingCancellation = null;
            SetRecordingState(false);
            await LoadSessionsAsync();
            if (_closingAfterRecording)
            {
                Close();
            }
        }
    }

    private void SetRecordingState(bool recording)
    {
        _startButton.IsEnabled = !recording;
        _stopButton.IsEnabled = recording;
        _sampleFrequency.IsEnabled = !recording;
    }

    private async Task LoadSessionsAsync()
    {
        if (!File.Exists(_databasePath))
        {
            _sessionsTree.Items.Clear();
            return;
        }

        await using var store = await TelemetryStore.OpenAsync(_databasePath);
        var sessions = await store.ListSessionsAsync(_carFilter.Text);
        _sessionsTree.Items.Clear();

        foreach (var session in sessions)
        {
            var sessionNode = new TreeViewItem
            {
                Header = CreateExportRow(
                    $"{session.StartedUtc.ToLocalTime():g} | {session.DriverName} | {session.TrackName} | {session.SessionType} | {session.CarName}",
                    session),
                Tag = session
            };

            var stints = await store.ListStintsAsync(session.Id);
            foreach (var stint in stints)
            {
                sessionNode.Items.Add(new TreeViewItem
                {
                    Header = CreateExportRow(
                        $"Stint {stint.StintNumber} | {stint.LapsDriven?.ToString(CultureInfo.CurrentCulture) ?? "N/D"} vueltas" +
                        $" | Neumático: N/D | Compuesto: {FormatTireCompound(stint.TireSubtypeFront, stint.TireSubtypeRear)}" +
                        $" | Gasolina inicial: {stint.StartingFuelLiters?.ToString("F1", CultureInfo.CurrentCulture) ?? "N/D"} L" +
                        $" | {stint.SampleFrequencyHz} Hz",
                        stint),
                    Tag = stint
                });
            }

            _sessionsTree.Items.Add(sessionNode);
        }
    }

    private Control CreateExportRow(string text, object exportTarget)
    {
        var exportButton = new Button
        {
            Content = "Exp.",
            Padding = new Thickness(5, 1),
            VerticalAlignment = VerticalAlignment.Center
        };
        exportButton.Click += async (_, eventArgs) =>
        {
            eventArgs.Handled = true;
            await ExportAsync(exportTarget);
        };

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center },
                exportButton
            }
        };
    }

    private static string FormatTireCompound(int? front, int? rear)
    {
        var frontName = GetTireCompoundName(front);
        var rearName = GetTireCompoundName(rear);
        if (front is null && rear is null)
        {
            return "N/D";
        }

        return front == rear
            ? frontName
            : $"Del. {frontName} / Tras. {rearName}";
    }

    private static string GetTireCompoundName(int? subtype)
    {
        return subtype switch
        {
            0 => "Primario",
            1 => "Alternativo",
            2 => "Blando",
            3 => "Medio",
            4 => "Duro",
            _ => "N/D"
        };
    }

    private async Task ReloadSessionsAfterStintAsync()
    {
        try
        {
            await LoadSessionsAsync();
        }
        catch (Exception exception)
        {
            _status.Text = $"Error al actualizar el listado: {exception.Message}";
        }
    }

    private async Task SelectExportDirectoryAsync()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            _status.Text = "No se pudo abrir el selector de carpetas.";
            return;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Seleccionar carpeta para exportar MoTeC",
            AllowMultiple = false
        });
        if (folders.Count == 0)
        {
            return;
        }

        _exportDirectory.Text = folders[0].Path.LocalPath;
        SaveExportDirectory();
    }

    private async Task ExportSelectedAsync()
    {
        if (_sessionsTree.SelectedItem is not TreeViewItem selectedNode)
        {
            _status.Text = "Selecciona una sesión o un stint para exportar.";
            return;
        }

        await ExportAsync(selectedNode.Tag);
    }

    private async Task ExportAsync(object? exportTarget)
    {
        if (exportTarget is not TelemetrySessionSummary &&
            exportTarget is not TelemetryStintSummary)
        {
            _status.Text = "El elemento seleccionado no se puede exportar.";
            return;
        }

        SaveExportDirectory();
        if (string.IsNullOrWhiteSpace(_settings.ExportDirectory))
        {
            _status.Text = "Selecciona una carpeta de exportación.";
            return;
        }

        try
        {
            Directory.CreateDirectory(_settings.ExportDirectory);
            await using var store = await TelemetryStore.OpenAsync(_databasePath);
            var sessions = await store.ListSessionsAsync();
            TelemetrySessionSummary? session;
            IReadOnlyList<TelemetryStintSummary> stints;

            if (exportTarget is TelemetrySessionSummary selectedSession)
            {
                session = selectedSession;
                stints = await store.ListStintsAsync(session.Id);
            }
            else
            {
                var selectedStint = (TelemetryStintSummary)exportTarget;
                session = sessions.FirstOrDefault(candidate => candidate.Id == selectedStint.SessionId);
                stints = [selectedStint];
            }

            if (session is null)
            {
                _status.Text = "No se encontró la sesión del stint seleccionado.";
                return;
            }

            foreach (var stint in stints)
            {
                var outputPath = CreateUniqueExportPath(_settings.ExportDirectory, session, stint);
                var samples = await store.ReadSamplesAsync(stint.Id);
                MotecLdExporter.Write(outputPath, session, stint, samples);
            }

            _status.Text = $"Exportados {stints.Count} stint(s) a {_settings.ExportDirectory}.";
        }
        catch (Exception exception)
        {
            _status.Text = $"Error al exportar: {exception.Message}";
        }
    }

    private bool TryGetSampleFrequency(out int frequency)
    {
        frequency = _sampleFrequency.SelectedItem?.ToString() switch
        {
            "20 Hz" => 20,
            "50 Hz" => 50,
            _ => 0
        };
        return frequency != 0;
    }

    private void SaveExportDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_exportDirectory.Text))
        {
            _settings.ExportDirectory = _exportDirectory.Text.Trim();
            SaveSettings();
        }
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Save();
        }
        catch (Exception exception)
        {
            _status.Text = $"No se pudo guardar la configuración: {exception.Message}";
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs eventArgs)
    {
        if (_recordingCancellation is null || _closingAfterRecording)
        {
            return;
        }

        eventArgs.Cancel = true;
        _closingAfterRecording = true;
        _recordingCancellation.Cancel();
    }

    private static string CreateUniqueExportPath(
        string directory,
        TelemetrySessionSummary session,
        TelemetryStintSummary stint)
    {
        var baseName = string.Join(
            "_",
            new[]
            {
                session.StartedUtc.ToLocalTime().ToString("yyyyMMdd_HHmmss"),
                session.TrackName,
                session.CarName,
                $"Stint_{stint.StintNumber:D2}"
            }.Select(SanitizeFileName));
        var path = Path.Combine(directory, $"{baseName}.ld");
        var suffix = 1;
        while (File.Exists(path))
        {
            path = Path.Combine(directory, $"{baseName}_{suffix++}.ld");
        }

        return path;
    }

    private static string SanitizeFileName(string value)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars().ToHashSet();
        var sanitized = string.Concat(value.Select(character =>
            invalidCharacters.Contains(character) ? '_' : character));
        return string.IsNullOrWhiteSpace(sanitized) ? "Unknown" : sanitized.Trim();
    }
}
