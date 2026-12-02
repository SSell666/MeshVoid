// MainWindow
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Input;
using Avalonia.Labs.Notifications;

namespace MeshVoidUI;

public partial class MainWindow : Window
{

    private NodeID? _myID;
    private RoutingTable? _table;
    private DHTServer? _server;
    private DHTProtocol? _protocol;
    private DiscoveryService? _discovery;
    private TcpServer? _tcpServer;
    private ChatService? _chatService;
    private ContactItem? _selectedContact;
    private string? _myNickname;
    private bool _started = false;
    private CryptoService _crypto = new();

    private readonly ObservableCollection<ContactItem> _contacts = new();
    private readonly Dictionary<string, ContactItem> _contactMap = new();
    private readonly Dictionary<string, ObservableCollection<MessageItem>> _chatLogs = new();

    public MainWindow()
    {
        InitializeComponent();

        Logger.OnLog += (msg) =>
        {
            Dispatcher.UIThread.InvokeAsync(() => AppendMessage("Система", msg, "SYSTEM"));
        };
        
        var systemContact = new ContactItem
        {
            ID = "SYSTEM",
            Nickname = "Система",
            EndPoint = ""
        };
        _contactMap["SYSTEM"] = systemContact;
        _contacts.Add(systemContact);
        
        _chatLogs["SYSTEM"] = new ObservableCollection<MessageItem>();
        ChatItemsControl.ItemsSource = _chatLogs["SYSTEM"];

        StartButton.Click += OnStartClick;
        PublishButton.Click += OnPublishClick;
        SendButton.Click += OnSendClick;
        PingButton.Click += OnPingClick;
        MessageBox.KeyDown += OnMessageKeyDown;
        ContactsList.ItemsSource = _contacts;
        ContactsList.SelectionChanged += OnContactSelected;
    }

    private async void OnStartClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_started) return;

        if (!int.TryParse(PortBox.Text, out int port) || port < 0 || port > 65535)
        {
            AppendMessage("[Система]", "Некорректный порт");
            return;
        }

        try
        {
            byte[] identityPub = _crypto.GetMyIdentityPublicKey();
            byte[] hash = System.Security.Cryptography.SHA1.HashData(identityPub);
            
            _myID = new NodeID(hash);
            _table = new RoutingTable(_myID, k: 8);

            if (System.IO.File.Exists("routing_table.json"))
            {
                try
                {
                    string json = System.IO.File.ReadAllText("routing_table.json");
                    
                    var dtos = System.Text.Json.JsonSerializer.Deserialize<List<NodeDto>>(json);

                    if (dtos != null)
                    {
                        foreach (var dto in dtos) _table.AddNode(dto.ToNode());
                        Logger.Log($"[System] Загружено {dtos.Count} узлов из кеша");
                    }
                }
                catch
                {}
            }
            
            _server = new DHTServer(port, _table, _myID);

            var publicEp = StunService.GetPublicEndPoint(_server.GetSocket());
            if (publicEp != null)
            {
                Logger.Log($"[STUN] Мой публичный адрес: {publicEp}");
            }
            
            _protocol = new DHTProtocol(_myID, port, _table, _server);
            _discovery = new DiscoveryService(_table, _myID, port, () => _protocol?.myNickname);
            _tcpServer = new TcpServer(port);
            _chatService = new ChatService(_myID, port, _crypto);

            _chatService.ChatMessageReceived += OnChatMessageReceived;
            _tcpServer.ConnectionAccepted += conn => _chatService.HandleIncomingConnection(conn);

            _ = Task.Run(() => _tcpServer.StartAsync());
            _ = Task.Run(() => _discovery.StartAsync());
            _ = Task.Run(() => _server.StartAsync());

            _started = true;
            StartButton.IsEnabled = false;

            AppendMessage("[Система]", $"Узел запущен на порту {port}");
            AppendMessage("[Система]", $"Мой ID: {_myID.ToString()[..16]}...");

            _ = Task.Run(RefreshContactsLoop);

            _ = Task.Run(async () =>
            {
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(30));
                    if (_table == null) continue;
                    try
                    {
                        var removed = _table.RemoveStale(TimeSpan.FromSeconds(90));
                        foreach (var node in removed)
                        {
                            Logger.Log($"[Reaper] Удален мертвый узел {node.ID.ToString()[..8]}...");
                        }
                    }
                    catch
                    {
                    }
                }
            });
        }
        catch (Exception ex)
        {
            AppendMessage("[Ошибка]", ex.Message);
        }
    }

    private async void OnPingClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!_started || _protocol == null) 
            return;
        
        string ipStr = PingIpBox.Text?.Trim() ?? "";
        string portStr = PingPortBox.Text?.Trim() ?? "";

        if (!IPAddress.TryParse(ipStr, out var ip) || !int.TryParse(portStr, out int port))
        {
            Logger.Log("[Система] Некорректный IP или порт для пинга");
            return;
        }

        var target = new IPEndPoint(ip, port);
        try
        {
            Logger.Log($"[NAT] Запуск ручного теста для {target}");

            if (!IsPrivateIp(target.Address))
            {
                Logger.Log($"[NAT] Отправка PUNCH-пакетов на {target}...");
                _ = _protocol.PunchAsync(target);
                await Task.Delay(1000);
            }
            
            bool alive = await _protocol.PingEndpointAsync(target, TimeSpan.FromSeconds(2));

            if (alive)
                Logger.Log($"[PING] Успех! Узел {target} ответил");
            else
                Logger.Log($"[PING] Таймаут! Узел {target} не ответил");
        }
        catch (Exception ex)
        {
            Logger.Log($"[Ping/Punch Error] {ex.Message}");
        }
    }

    private static bool IsPrivateIp(IPAddress ip)
    {
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            byte[] bytes = ip.GetAddressBytes();
            return bytes[0] == 10 ||
                   (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168);
        }
        return false;
    }
    
    private async Task RefreshContactsLoop()
    {
        while (true)
        {
            await Task.Delay(2000);
            if (_table == null || _myID == null) continue;

            try
            {
                var nodes = _table.FindClosest(_myID, 160);
                Dispatcher.UIThread.InvokeAsync(() => UpdateContacts(nodes));
            }
            catch {}
        }
    }

    private void UpdateContacts(List<Node> nodes)
    {
        var activeIds = new HashSet<string>();
        foreach (var node in nodes)
        {
            if (!node.ID.Equals(_myID))
                activeIds.Add(node.ID.ToHexString());
        }
        
        var toRemove = _contacts
            .Where(c => c.ID != "SYSTEM" && !activeIds.Contains(c.ID))
            .ToList();

        foreach (var contact in toRemove)
        {
            _contacts.Remove(contact);
            _contactMap.Remove(contact.ID);
            _chatLogs.Remove(contact.ID);
        }

        foreach (var node in nodes)
        {
            if (node.ID.Equals(_myID)) continue;
            string key = node.ID.ToHexString();

            if (!_contactMap.ContainsKey(key))
            {
                var contact = new ContactItem()
                {
                    ID = key,
                    Nickname = node.Nickname ?? "",
                    EndPoint = node.EndPoint.ToString()
                };

                _contactMap[key] = contact;
                _contacts.Add(contact);
                _chatLogs[key] = new ObservableCollection<MessageItem>();
            }
            else
            {
                if (!string.IsNullOrEmpty(node.Nickname) && _contactMap[key].Nickname != node.Nickname)
                {
                    _contactMap[key].Nickname = node.Nickname;
                    int index = _contacts.IndexOf(_contactMap[key]);
                    if (index >= 0)
                    {
                        _contacts[index] = new ContactItem
                        {
                            ID = key,
                            Nickname = node.Nickname,
                            EndPoint = node.EndPoint.ToString()
                        };
                        
                        _contactMap[key] = _contacts[index];
                    }
                }
            }
        }
    }

    private void OnContactSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (ContactsList.SelectedItem is ContactItem selected)
        {
            _selectedContact = selected;
            ChatHeader.Text = selected.ID == "SYSTEM"
            ? "Системные сообщения"
            : $"Чат с {selected.DisplayName}";
            ChatItemsControl.ItemsSource = _chatLogs[selected.ID];
        }
    }

    private async void OnPublishClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!_started || _protocol == null) return;

        string? nick = NicknameBox.Text?.Trim();
        if (string.IsNullOrEmpty(nick)) return;

        string selfIP = GetLocalIPAddress();
        string selfAddress = $"{selfIP}:{PortBox.Text}";
        
        bool ok = await _protocol.PublishAsync(nick, selfAddress);
        if (ok)
        {
            _myNickname = nick;
            _protocol.myNickname = nick;
            AppendMessage("[Система]", $"Ник '{nick}' опубликован");
        }
        else
        {
            AppendMessage("[Система]", $"Ник '{nick}' уже занят");
        }
    }

    private async void OnSendClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        await SendCurrentMessage();
    }

    private async void OnMessageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await SendCurrentMessage();
    }

    private async Task SendCurrentMessage()
    {
        if (!_started || _chatService == null) return;
        if (_selectedContact == null || _selectedContact.ID == "SYSTEM") return;

        string text = MessageBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(text)) return;

        try
        {
            var target = IPEndPoint.Parse(_selectedContact.EndPoint);

            if (!IsPrivateIp(target.Address))
            {
                _ = _protocol.PunchAsync(target);
                await Task.Delay(500);
            }
            
            await _chatService.SendChatAsync(target, text, _myNickname);
            
            AppendMessage("Я", text, _selectedContact.ID);
            MessageBox.Text = "";
        }
        catch (Exception ex)
        {
            AppendMessage("[Ошибка]", ex.Message, _selectedContact.ID);
        }
    }

    private void OnChatMessageReceived(NodeID senderID, string? nickname, string text)
    {
        string chatId = senderID.ToHexString();
        string display = nickname ?? senderID.ToString()[..8] + "...";
        
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!_chatLogs.ContainsKey(chatId)) _chatLogs[chatId] = new ObservableCollection<MessageItem>();

            if (!_contactMap.ContainsKey(chatId))
            {
                var contact = new ContactItem
                {
                    ID = chatId,
                    Nickname = nickname ?? "",
                    EndPoint = "unknown"
                };
                _contactMap[chatId] = contact;
                _contacts.Add(contact);
            }
            AppendMessage(display, text, chatId);

            bool shouldNotify = WindowState == WindowState.Minimized 
                                || !IsActive
                                || _selectedContact == null
                                || _selectedContact.ID != chatId;
            if (shouldNotify)
            {
                ShowNotification(display, text);
            }
        });
    }

    private void AppendMessage(string from, string text, string chatId = "SYSTEM")
    {
        if (!_chatLogs.ContainsKey(chatId)) return;

        _chatLogs[chatId].Add(new MessageItem
        {
            Header = $"[{DateTime.Now:HH:mm:ss}] {from}",
            Text = text
        });

        Dispatcher.UIThread.Post(() => ChatScrollViewer.ScrollToEnd(), DispatcherPriority.Background);
    }

    private static string GetLocalIPAddress()
    {
        try
        {
            var host = Dns.GetHostEntry(Dns.GetHostName());
            foreach (var ip in host.AddressList)
            {
                if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    return ip.ToString();
            }
        }
        catch
        {
            
        }
        return "127.0.0.1";
    }

    private void ShowNotification(string from, string text)
    {
        try
        {
            var notification = NativeNotificationManager.Current?.CreateNotification(null);

            if (notification != null)
            {
                notification.Title = "Новое сообщение";
                notification.Message = $"[{from}] {text}";
                notification.Show();
            }
        }
        catch (Exception ex) 
        {
            Logger.Log($"[Notification Error] {ex.Message}");
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_table != null)
        {
            try
            {
                var nodes = _table.ExportNodes();
                string json = System.Text.Json.JsonSerializer.Serialize(nodes);
                System.IO.File.WriteAllText("routing_table.json", json);
            }
            catch
            {}
        }
        base.OnClosing(e);
    }

}

public class ContactItem
{
    public string ID { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string EndPoint { get; set; } = "";
    
    public string DisplayName => string.IsNullOrEmpty(Nickname)
        ? $"{ID[..8]}... @ {EndPoint}"
        : $"{Nickname} @ {EndPoint}";
}

public class MessageItem
{
    public string Header { get; set; } = "";
    public string Text { get; set; } = "";
}
