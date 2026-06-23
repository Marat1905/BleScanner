using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BleScanner.Models;

namespace BleScanner.Services
{
    public interface IBleService
    {
        event Action<string> Log;
        event Action<BleCharacteristic, byte[]> NotificationReceived;

        Task<bool> IsBluetoothAvailableAsync();
        Task<IReadOnlyList<BleDevice>> ScanAsync(TimeSpan timeout, string? nameFilter = null, Guid[]? serviceUuids = null);
        Task<BleDevice> ConnectAsync(BleDevice device);
        Task DisconnectAsync(BleDevice device);
        Task<IReadOnlyList<BleCharacteristic>> DiscoverCharacteristicsAsync(BleDevice device);
        Task<byte[]?> ReadCharacteristicAsync(BleDevice device, BleCharacteristic characteristic);
        Task WriteCharacteristicAsync(BleDevice device, BleCharacteristic characteristic, byte[] data, bool withResponse = true);
        Task StartNotificationsAsync(BleDevice device, BleCharacteristic characteristic);
        Task StopNotificationsAsync(BleDevice device, BleCharacteristic characteristic);
    }
}