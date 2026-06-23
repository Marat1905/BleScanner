using System.Collections.ObjectModel;

namespace BleScanner.Models
{
    public class BleCharacteristic
    {
        public string Uuid { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool CanRead { get; set; }
        public bool CanWrite { get; set; }
        public bool CanNotify { get; set; }
        public bool IsNotifying { get; set; }
        public string LastValue { get; set; } = string.Empty;
        public ObservableCollection<string> Notifications { get; } = new();
    }
}