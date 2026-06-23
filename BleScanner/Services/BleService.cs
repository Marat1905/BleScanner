using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using BleScanner.Models;
using InTheHand.Bluetooth;

namespace BleScanner.Services
{
    public class BleService : IBleService
    {
        private readonly Dictionary<string, BluetoothDevice> _nativeDevices = new();
        private readonly Dictionary<string, GattCharacteristic> _nativeCharacteristics = new();
        private readonly Dictionary<string, EventHandler<GattCharacteristicValueChangedEventArgs>> _handlers = new();

        public event Action<string>? Log;
        public event Action<BleCharacteristic, byte[]>? NotificationReceived;

        private void OnLog(string msg)
        {
            Log?.Invoke($"[{DateTime.Now:HH:mm:ss.fff}] {msg}");
        }

        // ──────────────────────────────────────────────
        //  Проверка доступности Bluetooth
        // ──────────────────────────────────────────────
        public async Task<bool> IsBluetoothAvailableAsync()
        {
            try
            {
                return await Bluetooth.GetAvailabilityAsync();
            }
            catch (Exception ex)
            {
                OnLog($"Ошибка проверки Bluetooth: {ex.Message}");
                return false;
            }
        }

        // ──────────────────────────────────────────────
        //  Сканирование через RequestLEScanAsync + AdvertisementReceived
        // ──────────────────────────────────────────────
        public async Task<IReadOnlyList<BleDevice>> ScanAsync(
            TimeSpan timeout,
            string? nameFilter = null,
            Guid[]? serviceUuids = null)
        {
            var result = new List<BleDevice>();
            var seenIds = new HashSet<string>();
            var lockObj = new object();

            OnLog($"Сканирование {timeout.TotalSeconds} сек...");

            BluetoothLEScan? scan = null;

            try
            {
                // Запускаем LE-сканирование
                var scanOptions = new BluetoothLEScanOptions
                {
                    AcceptAllAdvertisements = true
                };

                scan = await Bluetooth.RequestLEScanAsync(scanOptions);

                // Обработчик рекламных пакетов
                EventHandler<BluetoothAdvertisingEvent> onAdvertisement = (sender, e) =>
                {
                    try
                    {
                        var dev = e.Device;
                        if (dev == null) return;

                        var name = e.Name ?? dev.Name ?? string.Empty;

                        // Фильтр по имени
                        if (!string.IsNullOrEmpty(nameFilter) &&
                            name.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) < 0)
                            return;

                        lock (lockObj)
                        {
                            if (!seenIds.Add(dev.Id))
                                return; // уже видели

                            var model = new BleDevice
                            {
                                Id = dev.Id,
                                Name = string.IsNullOrEmpty(name) ? "(без имени)" : name,
                                Rssi = e.Rssi
                            };

                            _nativeDevices[dev.Id] = dev;
                            result.Add(model);
                        }

                        OnLog($"Найдено: {(string.IsNullOrEmpty(name) ? "(без имени)" : name)} " +
                              $"[{dev.Id}] RSSI={e.Rssi}");
                    }
                    catch (Exception ex)
                    {
                        OnLog($"Ошибка в обработчике рекламы: {ex.Message}");
                    }
                };

                Bluetooth.AdvertisementReceived += onAdvertisement;

                // Ждём указанное время
                await Task.Delay(timeout);

                // Останавливаем сканирование
                Bluetooth.AdvertisementReceived -= onAdvertisement;
                scan.Stop();

                OnLog($"Всего найдено устройств: {result.Count}");
            }
            catch (Exception ex)
            {
                OnLog($"Ошибка сканирования: {ex.Message}");

                // Попытка остановить сканирование при ошибке
                try { scan?.Stop(); } catch { }
            }

            return result;
        }

        // ──────────────────────────────────────────────
        //  Подключение
        // ──────────────────────────────────────────────
        public async Task<BleDevice> ConnectAsync(BleDevice device)
        {
            try
            {
                if (!_nativeDevices.TryGetValue(device.Id, out var native))
                {
                    OnLog($"Устройство {device.Name} не найдено в кэше.");
                    return device;
                }

                OnLog($"Подключение к {device.Name}...");
                await native.Gatt.ConnectAsync();
                device.IsConnected = true;
                OnLog($"Подключено к {device.Name}");
            }
            catch (Exception ex)
            {
                OnLog($"Ошибка подключения: {ex.Message}");
                device.IsConnected = false;
            }

            return device;
        }

        // ──────────────────────────────────────────────
        //  Отключение
        // ──────────────────────────────────────────────
        public Task DisconnectAsync(BleDevice device)
        {
            try
            {
                if (_nativeDevices.TryGetValue(device.Id, out var native))
                {
                    native.Gatt?.Disconnect();
                    OnLog($"Отключено от {device.Name}");
                }

                device.IsConnected = false;
            }
            catch (Exception ex)
            {
                OnLog($"Ошибка отключения: {ex.Message}");
            }

            return Task.CompletedTask;
        }

        // ──────────────────────────────────────────────
        //  Обнаружение сервисов и характеристик
        // ──────────────────────────────────────────────
        public async Task<IReadOnlyList<BleCharacteristic>> DiscoverCharacteristicsAsync(BleDevice device)
        {
            var result = new List<BleCharacteristic>();

            try
            {
                if (!_nativeDevices.TryGetValue(device.Id, out var native))
                    return result;

                var services = await native.Gatt.GetPrimaryServicesAsync();
                OnLog($"Найдено сервисов: {services.Count}");

                foreach (var service in services)
                {
                    OnLog($"  Сервис: {service.Uuid}");

                    IReadOnlyList<GattCharacteristic> chars;
                    try
                    {
                        chars = await service.GetCharacteristicsAsync();
                    }
                    catch (Exception ex)
                    {
                        OnLog($"  Не удалось прочитать характеристики сервиса {service.Uuid}: {ex.Message}");
                        continue;
                    }

                    foreach (var c in chars)
                    {
                        var props = c.Properties;
                        var model = new BleCharacteristic
                        {
                            Uuid = c.Uuid.ToString(),
                            Name = GetCharacteristicFriendlyName(c.Uuid),
                            CanRead = props.HasFlag(GattCharacteristicProperties.Read),
                            CanWrite = props.HasFlag(GattCharacteristicProperties.Write) ||
                                       props.HasFlag(GattCharacteristicProperties.WriteWithoutResponse),
                            CanNotify = props.HasFlag(GattCharacteristicProperties.Notify) ||
                                        props.HasFlag(GattCharacteristicProperties.Indicate)
                        };

                        var key = $"{device.Id}|{c.Uuid}";
                        _nativeCharacteristics[key] = c;

                        result.Add(model);
                        OnLog($"    Характеристика: {model.Name} [R={model.CanRead} W={model.CanWrite} N={model.CanNotify}]");
                    }
                }
            }
            catch (Exception ex)
            {
                OnLog($"Ошибка обнаружения характеристик: {ex.Message}");
            }

            return result;
        }

        // ──────────────────────────────────────────────
        //  Чтение характеристики
        // ──────────────────────────────────────────────
        public async Task<byte[]?> ReadCharacteristicAsync(BleDevice device, BleCharacteristic characteristic)
        {
            try
            {
                var key = $"{device.Id}|{characteristic.Uuid}";
                if (!_nativeCharacteristics.TryGetValue(key, out var c))
                {
                    OnLog("Характеристика не найдена в кэше.");
                    return null;
                }

                byte[] bytes = await c.ReadValueAsync();
                characteristic.LastValue = BytesToString(bytes);
                OnLog($"Read [{characteristic.Uuid}]: {characteristic.LastValue}");
                return bytes;
            }
            catch (Exception ex)
            {
                OnLog($"Ошибка чтения: {ex.Message}");
                return null;
            }
        }

        // ──────────────────────────────────────────────
        //  Запись в характеристику
        // ──────────────────────────────────────────────
        public async Task WriteCharacteristicAsync(
            BleDevice device,
            BleCharacteristic characteristic,
            byte[] data,
            bool withResponse = true)
        {
            try
            {
                var key = $"{device.Id}|{characteristic.Uuid}";
                if (!_nativeCharacteristics.TryGetValue(key, out var c))
                {
                    OnLog("Характеристика не найдена в кэше.");
                    return;
                }

                if (withResponse)
                    await c.WriteValueWithResponseAsync(data);
                else
                    await c.WriteValueWithoutResponseAsync(data);

                OnLog($"Write [{characteristic.Uuid}]: {BytesToString(data)}");
            }
            catch (Exception ex)
            {
                OnLog($"Ошибка записи: {ex.Message}");
            }
        }

        // ──────────────────────────────────────────────
        //  Подписка на уведомления (Notify / Indicate)
        // ──────────────────────────────────────────────
        public async Task StartNotificationsAsync(BleDevice device, BleCharacteristic characteristic)
        {
            try
            {
                var key = $"{device.Id}|{characteristic.Uuid}";
                if (!_nativeCharacteristics.TryGetValue(key, out var c))
                    return;

                // Создаём обработчик
                EventHandler<GattCharacteristicValueChangedEventArgs> handler = (sender, e) =>
                {
                    try
                    {
                        byte[] bytes = e.Value ?? Array.Empty<byte>();
                        // Все изменения UI-свойств выполняем в потоке Dispatcher
                        Application.Current?.Dispatcher.Invoke(() =>
                        {
                            characteristic.LastValue = BytesToString(bytes);
                            string entry = $"[{DateTime.Now:HH:mm:ss.fff}] {characteristic.LastValue}";
                            characteristic.Notifications.Add(entry);
                            while (characteristic.Notifications.Count > 200)
                                characteristic.Notifications.RemoveAt(0);
                        });

                        NotificationReceived?.Invoke(characteristic, bytes);
                    }
                    catch (Exception ex)
                    {
                        OnLog($"Ошибка в обработчике уведомления: {ex.Message}");
                    }
                };

                // Снимаем предыдущий обработчик, если был
                if (_handlers.TryGetValue(key, out var oldHandler))
                    c.CharacteristicValueChanged -= oldHandler;

                _handlers[key] = handler;
                c.CharacteristicValueChanged += handler;

                await c.StartNotificationsAsync();
                characteristic.IsNotifying = true;
                OnLog($"Notifications STARTED: {characteristic.Uuid}");
            }
            catch (Exception ex)
            {
                OnLog($"Ошибка подписки на уведомления: {ex.Message}");
            }
        }

        // ──────────────────────────────────────────────
        //  Отписка от уведомлений
        // ──────────────────────────────────────────────
        public async Task StopNotificationsAsync(BleDevice device, BleCharacteristic characteristic)
        {
            try
            {
                var key = $"{device.Id}|{characteristic.Uuid}";
                if (!_nativeCharacteristics.TryGetValue(key, out var c))
                    return;

                await c.StopNotificationsAsync();

                if (_handlers.TryGetValue(key, out var handler))
                {
                    c.CharacteristicValueChanged -= handler;
                    _handlers.Remove(key);
                }

                characteristic.IsNotifying = false;
                OnLog($"Notifications STOPPED: {characteristic.Uuid}");
            }
            catch (Exception ex)
            {
                OnLog($"Ошибка отписки: {ex.Message}");
            }
        }

        // ──────────────────────────────────────────────
        //  Вспомогательные методы
        // ──────────────────────────────────────────────
        private static string BytesToString(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
                return "(empty)";

            // Пробуем как UTF-8 текст
            string text = Encoding.UTF8.GetString(bytes);
            bool printable = text.All(ch =>
                !char.IsControl(ch) || ch == '\n' || ch == '\r' || ch == '\t');

            if (printable && text.Length > 0)
                return text;

            // Иначе как hex
            return BitConverter.ToString(bytes).Replace('-', ' ');
        }

        private static string GetCharacteristicFriendlyName(Guid uuid)
        {
            string s = uuid.ToString().ToLowerInvariant();
            return s switch
            {
                "00002a00-0000-1000-8000-00805f9b34fb" => "Device Name",
                "00002a01-0000-1000-8000-00805f9b34fb" => "Appearance",
                "00002a04-0000-1000-8000-00805f9b34fb" => "Peripheral Preferred Connection Params",
                "00002a19-0000-1000-8000-00805f9b34fb" => "Battery Level",
                "00002a23-0000-1000-8000-00805f9b34fb" => "System ID",
                "00002a24-0000-1000-8000-00805f9b34fb" => "Model Number",
                "00002a25-0000-1000-8000-00805f9b34fb" => "Serial Number",
                "00002a26-0000-1000-8000-00805f9b34fb" => "Firmware Revision",
                "00002a27-0000-1000-8000-00805f9b34fb" => "Hardware Revision",
                "00002a28-0000-1000-8000-00805f9b34fb" => "Software Revision",
                "00002a29-0000-1000-8000-00805f9b34fb" => "Manufacturer Name",
                "00002a37-0000-1000-8000-00805f9b34fb" => "Heart Rate Measurement",
                "00002a38-0000-1000-8000-00805f9b34fb" => "Body Sensor Location",
                _ => uuid.ToString()
            };
        }
    }
}