using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using BleScanner.Models;
using BleScanner.Services;

namespace BleScanner.ViewModels
{
    public class MainViewModel : BaseViewModel
    {
        private readonly IBleService _ble;

        public MainViewModel(IBleService ble)
        {
            _ble = ble;

            // Общий лог приложения
            _ble.Log += msg => Application.Current?.Dispatcher.Invoke(() =>
            {
                LogMessages.Add(msg);
                // Ограничиваем размер лога
                while (LogMessages.Count > 500)
                    LogMessages.RemoveAt(0);
            });

            // Лог ответов устройства (Read + Notifications)
            _ble.NotificationReceived += (ch, data) =>
            {
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    var line = $"[{DateTime.Now:HH:mm:ss.fff}] NOTIFY  [{ch.Uuid}]  {BytesToDisplayString(data)}";
                    AppendResponse(line);
                });
            };

            ScanCommand = new AsyncRelayCommand(ScanAsync);
            ConnectCommand = new AsyncRelayCommand(async () => await ConnectAsync(SelectedDevice), () => SelectedDevice != null && !SelectedDevice.IsConnected);
            DisconnectCommand = new AsyncRelayCommand(async () => await DisconnectAsync(SelectedDevice), () => SelectedDevice?.IsConnected == true);
            DiscoverCommand = new AsyncRelayCommand(async () => await DiscoverAsync(SelectedDevice), () => SelectedDevice?.IsConnected == true);
            ReadCommand = new AsyncRelayCommand(async () => await ReadAsync(SelectedCharacteristic), () => SelectedCharacteristic?.CanRead == true);
            WriteCommand = new AsyncRelayCommand(async () => await WriteAsync(SelectedCharacteristic), () => SelectedCharacteristic?.CanWrite == true);
            SubscribeCommand = new AsyncRelayCommand(async () => await SubscribeAsync(SelectedCharacteristic), () => SelectedCharacteristic?.CanNotify == true && SelectedCharacteristic?.IsNotifying == false);
            UnsubscribeCommand = new AsyncRelayCommand(async () => await UnsubscribeAsync(SelectedCharacteristic), () => SelectedCharacteristic?.IsNotifying == true);
            CopyResponseLogCommand = new RelayCommand(CopyResponseLog);
            ClearResponseLogCommand = new RelayCommand(() => DeviceResponseLog = string.Empty);
        }

        public ObservableCollection<BleDevice> Devices { get; } = new();
        public ObservableCollection<string> LogMessages { get; } = new();

        private BleDevice? _selectedDevice;
        public BleDevice? SelectedDevice
        {
            get => _selectedDevice;
            set
            {
                if (SetProperty(ref _selectedDevice, value))
                    OnPropertyChanged(nameof(SelectedDevice));
            }
        }

        private BleCharacteristic? _selectedCharacteristic;
        public BleCharacteristic? SelectedCharacteristic
        {
            get => _selectedCharacteristic;
            set => SetProperty(ref _selectedCharacteristic, value);
        }

        private bool _isScanning;
        public bool IsScanning
        {
            get => _isScanning;
            set => SetProperty(ref _isScanning, value);
        }

        private string _nameFilter = string.Empty;
        public string NameFilter
        {
            get => _nameFilter;
            set => SetProperty(ref _nameFilter, value);
        }

        private int _scanTimeoutSeconds = 5;
        public int ScanTimeoutSeconds
        {
            get => _scanTimeoutSeconds;
            set => SetProperty(ref _scanTimeoutSeconds, value);
        }

        private string _writeText = string.Empty;
        public string WriteText
        {
            get => _writeText;
            set => SetProperty(ref _writeText, value);
        }

        private bool _writeAsHex;
        public bool WriteAsHex
        {
            get => _writeAsHex;
            set => SetProperty(ref _writeAsHex, value);
        }

        private bool _writeWithResponse = true;
        public bool WriteWithResponse
        {
            get => _writeWithResponse;
            set => SetProperty(ref _writeWithResponse, value);
        }

        // ──────────────────────────────────────────────
        //  НОВОЕ: лог ответов устройства
        // ──────────────────────────────────────────────
        private string _deviceResponseLog = string.Empty;
        public string DeviceResponseLog
        {
            get => _deviceResponseLog;
            set => SetProperty(ref _deviceResponseLog, value);
        }

        public AsyncRelayCommand ScanCommand { get; }
        public AsyncRelayCommand ConnectCommand { get; }
        public AsyncRelayCommand DisconnectCommand { get; }
        public AsyncRelayCommand DiscoverCommand { get; }
        public AsyncRelayCommand ReadCommand { get; }
        public AsyncRelayCommand WriteCommand { get; }
        public AsyncRelayCommand SubscribeCommand { get; }
        public AsyncRelayCommand UnsubscribeCommand { get; }

        public RelayCommand CopyResponseLogCommand { get; }
        public RelayCommand ClearResponseLogCommand { get; }

        private void AppendResponse(string line)
        {
            DeviceResponseLog += line + Environment.NewLine;

            // Ограничиваем размер лога (последние 500 строк)
            var lines = DeviceResponseLog.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
            if (lines.Length > 500)
            {
                DeviceResponseLog = string.Join(Environment.NewLine,
                    lines.Skip(lines.Length - 500));
            }
        }

        private void CopyResponseLog()
        {
            try
            {
                if (!string.IsNullOrEmpty(DeviceResponseLog))
                    Clipboard.SetText(DeviceResponseLog);
            }
            catch (Exception ex)
            {
                LogMessages.Add($"[ERROR] Не удалось скопировать: {ex.Message}");
            }
        }

        private async Task ScanAsync()
        {
            IsScanning = true;
            try
            {
                Devices.Clear();
                var timeout = TimeSpan.FromSeconds(ScanTimeoutSeconds > 0 ? ScanTimeoutSeconds : 5);
                var devices = await _ble.ScanAsync(timeout,
                    string.IsNullOrWhiteSpace(NameFilter) ? null : NameFilter);

                foreach (var d in devices)
                    Devices.Add(d);
            }
            finally
            {
                IsScanning = false;
            }
        }

        private async Task ConnectAsync(BleDevice? device)
        {
            if (device == null) return;
            await _ble.ConnectAsync(device);
            OnPropertyChanged(nameof(SelectedDevice));
        }

        private async Task DisconnectAsync(BleDevice? device)
        {
            if (device == null) return;
            await _ble.DisconnectAsync(device);
            device.Characteristics.Clear();
            OnPropertyChanged(nameof(SelectedDevice));
        }

        private async Task DiscoverAsync(BleDevice? device)
        {
            if (device == null) return;
            device.Characteristics.Clear();
            var chars = await _ble.DiscoverCharacteristicsAsync(device);
            foreach (var c in chars)
                device.Characteristics.Add(c);
        }

        private async Task ReadAsync(BleCharacteristic? ch)
        {
            if (ch == null || SelectedDevice == null) return;
            var bytes = await _ble.ReadCharacteristicAsync(SelectedDevice, ch);
            if (bytes != null)
            {
                var line = $"[{DateTime.Now:HH:mm:ss.fff}] READ    [{ch.Uuid}]  {BytesToDisplayString(bytes)}";
                AppendResponse(line);
            }
        }

        private async Task WriteAsync(BleCharacteristic? ch)
        {
            if (ch == null || SelectedDevice == null) return;
            byte[] data;
            if (WriteAsHex)
            {
                data = HexToBytes(WriteText);
            }
            else
            {
                data = Encoding.UTF8.GetBytes(WriteText ?? string.Empty);
            }
            await _ble.WriteCharacteristicAsync(SelectedDevice, ch, data, WriteWithResponse);
        }

        private async Task SubscribeAsync(BleCharacteristic? ch)
        {
            if (ch == null || SelectedDevice == null) return;
            await _ble.StartNotificationsAsync(SelectedDevice, ch);
        }

        private async Task UnsubscribeAsync(BleCharacteristic? ch)
        {
            if (ch == null || SelectedDevice == null) return;
            await _ble.StopNotificationsAsync(SelectedDevice, ch);
        }

        private static byte[] HexToBytes(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return Array.Empty<byte>();
            hex = hex.Replace("-", " ").Replace("0x", "").Replace(",", " ");
            var parts = hex.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var bytes = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                bytes[i] = Convert.ToByte(parts[i], 16);
            }
            return bytes;
        }

        private static string BytesToDisplayString(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "(empty)";
            var text = Encoding.UTF8.GetString(bytes);
            bool printable = text.All(c => !char.IsControl(c) || c == '\n' || c == '\r' || c == '\t');
            if (printable && text.Length > 0)
                return text;
            return BitConverter.ToString(bytes).Replace('-', ' ');
        }
    }
}