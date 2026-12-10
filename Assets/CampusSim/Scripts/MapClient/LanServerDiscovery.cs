using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;
using UnityEngine.Networking;

namespace InhaExpress.Client.MapClient
{
    /// <summary>
    /// Finds the PC campus server on the phone's own Wi-Fi without the passenger typing an address.
    /// It asks every host of the phone's IPv4 /24 for <c>/v1/desktop/info</c> and accepts the first
    /// one that identifies itself as the Inha Mobil server. Plain HTTP requests only: no broadcast or
    /// multicast, so it needs no special iOS entitlement (only the local-network permission prompt).
    /// It cannot cross Wi-Fi client isolation, and larger-than-/24 networks are only partly searched.
    /// </summary>
    public sealed class LanServerDiscovery
    {
        public const string ServiceId = "inha-mobil-local-demo";
        public const int DefaultPort = 8765;
        private const int Parallel = 64;
        private const int TimeoutSeconds = 2;

        [Serializable] private sealed class DesktopInfo { public string service_id; }

        public bool Running { get; private set; }
        public string FoundUrl { get; private set; }
        public int Probed { get; private set; }
        public int Total { get; private set; }

        /// <summary>Hosts to ask, nearest to the phone's own address first.</summary>
        public static List<string> CandidateHosts(IEnumerable<IPAddress> localAddresses, bool includeLoopback)
        {
            var hosts = new List<string>();
            if (includeLoopback) hosts.Add("127.0.0.1");
            foreach (var address in localAddresses)
            {
                if (address == null || address.AddressFamily != AddressFamily.InterNetwork || !IsPrivate(address)) continue;
                var bytes = address.GetAddressBytes();
                int own = bytes[3];
                // The phone's own address too: in the Editor the server can run on this machine.
                var order = new List<int>();
                for (int host = 1; host <= 254; host++) order.Add(host);
                order.Sort((a, b) => Math.Abs(a - own).CompareTo(Math.Abs(b - own)));
                foreach (int host in order)
                {
                    string ip = bytes[0] + "." + bytes[1] + "." + bytes[2] + "." + host;
                    if (!hosts.Contains(ip)) hosts.Add(ip);
                }
            }
            return hosts;
        }

        public static bool IsPrivate(IPAddress address)
        {
            var b = address.GetAddressBytes();
            return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168));
        }

        /// <summary>The device's IPv4 addresses, gathered three ways because each fails on some platform.</summary>
        public static List<IPAddress> LocalAddresses()
        {
            var found = new List<IPAddress>();
            void Add(IPAddress ip)
            {
                if (ip != null && ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip) && !found.Contains(ip))
                    found.Add(ip);
            }
            // The interface the OS would route through; a UDP "connect" sends no packet.
            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Connect("10.255.255.255", 9);
                Add((socket.LocalEndPoint as IPEndPoint)?.Address);
            }
            catch (Exception) { }
            try
            {
                foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var entry in adapter.GetIPProperties().UnicastAddresses) Add(entry.Address);
                }
            }
            catch (Exception) { }
            try { foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName())) Add(ip); }
            catch (Exception) { }
            return found;
        }

        /// <param name="includeLoopback">Ask this machine first; defaults to the Editor only.</param>
        public IEnumerator Search(int port = DefaultPort, bool? includeLoopback = null)
        {
            Running = true; FoundUrl = null; Probed = 0;
            var hosts = CandidateHosts(LocalAddresses(), includeLoopback ?? Application.isEditor);
            Total = hosts.Count;
            var inFlight = new List<(UnityWebRequest request, string url)>(Parallel);
            int next = 0;
            try
            {
                while (FoundUrl == null && (next < hosts.Count || inFlight.Count > 0))
                {
                    while (inFlight.Count < Parallel && next < hosts.Count)
                    {
                        string url = "http://" + hosts[next++] + ":" + port;
                        var request = UnityWebRequest.Get(url + "/v1/desktop/info");
                        request.timeout = TimeoutSeconds;
                        try { request.SendWebRequest(); }
                        catch (InvalidOperationException)
                        {
                            // Plain HTTP refused by Player Settings (the Editor allows only localhost;
                            // mobile builds allow it). Counts as one host with no server.
                            request.Dispose(); Probed++;
                            continue;
                        }
                        inFlight.Add((request, url));
                    }
                    yield return null;
                    for (int i = inFlight.Count - 1; i >= 0; i--)
                    {
                        var (request, url) = inFlight[i];
                        if (!request.isDone) continue;
                        Probed++;
                        if (FoundUrl == null && request.result == UnityWebRequest.Result.Success && Identifies(request.downloadHandler.text))
                            FoundUrl = url;
                        request.Dispose();
                        inFlight.RemoveAt(i);
                    }
                }
            }
            finally
            {
                foreach (var (request, _) in inFlight) { request.Abort(); request.Dispose(); }
                Running = false;
            }
        }

        public static bool Identifies(string json)
        {
            try { return JsonUtility.FromJson<DesktopInfo>(json)?.service_id == ServiceId; }
            catch (Exception) { return false; }
        }
    }
}
