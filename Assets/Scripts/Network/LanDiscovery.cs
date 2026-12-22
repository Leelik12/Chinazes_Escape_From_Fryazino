using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace RacingProject.Network
{
    // Поиск игры в локальной сети: хост раз в секунду рассылает UDP broadcast с портом игры, версией сборки
    // и именем компьютера, клиент слушает порт обнаружения и берёт адрес хоста из отправителя пакета
    public sealed class LanDiscovery : IDisposable
    {
        public const int DiscoveryPort = 47777;
        // Менять при несовместимых сетевых изменениях, независимо от версии продукта.
        // Та же версия у LAN-анонса и в NetworkConfig при подключении по адресу.
        public const ushort WireProtocolVersion = 3;
        public static string ConnectionToken => Application.version + "|" + WireProtocolVersion;
        // Чужие программы на том же порту не примем за хост. Подпись прежняя, чтобы игру старой версии
        // (её пакет — только подпись и порт) было видно в списке как несовместимую
        private const string Signature = "RACINGPROJECT_LAN_1";

        // Объявление хоста: адрес, порт, версия сборки (пусто — старая версия без неё) и имя компьютера
        public struct Announcement
        {
            public string address;
            public ushort port;
            public string version;
            public string hostName;
            public ushort wireProtocolVersion;

            public bool Compatible => version == Application.version && wireProtocolVersion == WireProtocolVersion;
        }
        private const float BroadcastInterval = 1f;

        private UdpClient socket;
        private List<IPEndPoint> broadcastTargets;
        private byte[] announcement;
        private float nextBroadcastTime;

        public bool IsBroadcasting => socket != null && announcement != null;
        public bool IsListening => socket != null && announcement == null;

        public void StartBroadcasting(ushort gamePort)
        {
            Stop();
            try
            {
                socket = new UdpClient { EnableBroadcast = true };
                broadcastTargets = GetBroadcastTargets();
                // Разделитель «|» в имени компьютера не встречается, но на всякий случай убираем
                string hostName = Environment.MachineName.Replace("|", "");
                announcement = Encoding.UTF8.GetBytes(Signature + "|" + gamePort + "|" + Application.version +
                    "|" + hostName + "|" + WireProtocolVersion);
                nextBroadcastTime = 0f;
            }
            catch (Exception e)
            {
                Debug.LogWarning("LAN discovery: не удалось начать рассылку: " + e.Message);
                Stop();
            }
        }

        public bool StartListening()
        {
            Stop();
            try
            {
                socket = new UdpClient();
                // Порт можно делить с другим экземпляром игры на этом же компьютере
                socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                socket.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("LAN discovery: не удалось открыть порт " + DiscoveryPort + ": " + e.Message);
                Stop();
                return false;
            }
        }

        // Хост вызывает каждый кадр, рассылка идёт раз в BroadcastInterval
        public void Tick(float time)
        {
            if (!IsBroadcasting || time < nextBroadcastTime)
                return;
            nextBroadcastTime = time + BroadcastInterval;

            foreach (IPEndPoint target in broadcastTargets)
            {
                try
                {
                    socket.Send(announcement, announcement.Length, target);
                }
                catch (SocketException)
                {
                    // Отдельный адаптер может быть недоступен — остальным всё равно отправляем
                }
            }
        }

        // Клиент вызывает каждый кадр; true, если пришло объявление хоста
        public bool TryReceive(out Announcement found)
        {
            found = default;
            if (!IsListening)
                return false;

            try
            {
                while (socket.Available > 0)
                {
                    IPEndPoint sender = null;
                    byte[] data = socket.Receive(ref sender);
                    string[] parts = Encoding.UTF8.GetString(data).Split('|');
                    if (parts.Length >= 2 && parts[0] == Signature && ushort.TryParse(parts[1], out ushort port))
                    {
                        ushort protocol = 0;
                        if (parts.Length >= 5)
                            ushort.TryParse(parts[4], out protocol);
                        found = new Announcement
                        {
                            address = sender.Address.ToString(),
                            port = port,
                            version = parts.Length >= 3 ? parts[2] : "",
                            hostName = parts.Length >= 4 ? parts[3] : sender.Address.ToString(),
                            wireProtocolVersion = protocol,
                        };
                        return true;
                    }
                }
            }
            catch (SocketException)
            {
                // Windows сообщает так о недоставленных пакетах — просто ждём следующих
            }
            return false;
        }

        public void Stop()
        {
            socket?.Close();
            socket = null;
            announcement = null;
            broadcastTargets = null;
        }

        public void Dispose()
        {
            Stop();
        }

        // IPv4-адреса этого компьютера в локальных сетях — их показывает хост, чтобы клиент мог
        // подключиться по адресу (-connect), если broadcast не проходит
        // Сначала адаптеры со шлюзом (Wi-Fi, Ethernet); виртуальные сети без шлюза — только если других нет
        public static List<string> GetLocalAddresses()
        {
            List<string> addresses = GetLocalAddresses(true);
            return addresses.Count > 0 ? addresses : GetLocalAddresses(false);
        }

        private static List<string> GetLocalAddresses(bool withGatewayOnly)
        {
            var addresses = new List<string>();
            try
            {
                foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up
                        || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;

                    IPInterfaceProperties properties = adapter.GetIPProperties();
                    if (withGatewayOnly && !HasIPv4Gateway(properties))
                        continue;

                    foreach (UnicastIPAddressInformation info in properties.UnicastAddresses)
                    {
                        byte[] ip = info.Address.GetAddressBytes();
                        // 169.254.x.x — адаптер без сети, по нему не подключиться
                        if (info.Address.AddressFamily != AddressFamily.InterNetwork || (ip[0] == 169 && ip[1] == 254))
                            continue;

                        string address = info.Address.ToString();
                        if (!addresses.Contains(address))
                            addresses.Add(address);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("LAN discovery: не удалось получить список адаптеров: " + e.Message);
            }
            return addresses;
        }

        private static bool HasIPv4Gateway(IPInterfaceProperties properties)
        {
            foreach (GatewayIPAddressInformation gateway in properties.GatewayAddresses)
            {
                if (gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any))
                    return true;
            }
            return false;
        }

        // Общий broadcast Windows отправляет только через один адаптер, поэтому шлём ещё и в broadcast
        // каждой IPv4-подсети (Wi-Fi, Ethernet), а также на loopback для запуска двух копий на одном ПК
        private static List<IPEndPoint> GetBroadcastTargets()
        {
            var targets = new List<IPEndPoint>
            {
                new IPEndPoint(IPAddress.Broadcast, DiscoveryPort),
                new IPEndPoint(IPAddress.Loopback, DiscoveryPort)
            };

            try
            {
                foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up
                        || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;

                    foreach (UnicastIPAddressInformation info in adapter.GetIPProperties().UnicastAddresses)
                    {
                        if (info.Address.AddressFamily != AddressFamily.InterNetwork || info.IPv4Mask == null)
                            continue;

                        byte[] ip = info.Address.GetAddressBytes();
                        byte[] mask = info.IPv4Mask.GetAddressBytes();
                        for (int i = 0; i < ip.Length; i++)
                            ip[i] |= (byte)~mask[i];

                        var target = new IPEndPoint(new IPAddress(ip), DiscoveryPort);
                        if (!targets.Contains(target))
                            targets.Add(target);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("LAN discovery: не удалось получить список адаптеров: " + e.Message);
            }
            return targets;
        }
    }
}
