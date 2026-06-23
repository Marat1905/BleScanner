using System.Collections.ObjectModel;

namespace BleScanner.Models
{
    public class BleDevice
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int Rssi { get; set; }
        public bool IsConnected { get; set; }
        public ObservableCollection<BleCharacteristic> Characteristics { get; } = new();
    }
}