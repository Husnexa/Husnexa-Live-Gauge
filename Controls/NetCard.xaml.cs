using System;
using System.Windows;
using System.Windows.Controls;
using HusnexaLiveGauge.Services;

namespace HusnexaLiveGauge.Controls;

/// <summary>One network adapter (Ethernet or Wi-Fi): live download / upload with charts and link details.</summary>
public partial class NetCard : UserControl
{
    public NetCard()
    {
        InitializeComponent();
    }

    public string Title
    {
        get => TitleText.Text;
        set => TitleText.Text = value;
    }

    public void Update(NetReading n)
    {
        BadgeText.Text = n.LinkMbps > 0 ? $"LINK  {n.LinkMbps:0} Mbps" : "";

        System.Windows.Automation.AutomationProperties.SetName(this,
            $"{Title}: download {Fmt.Speed(n.DownBps, out var dn)} {dn}, upload {Fmt.Speed(n.UpBps, out var un)} {un}");

        DownValue.Text = Fmt.Speed(n.DownBps, out var du);
        DownUnit.Text = du;
        DownSub.Text = Fmt.Alt(n.DownBps);
        DownSpark.Push(n.DownBps);

        UpValue.Text = Fmt.Speed(n.UpBps, out var uu);
        UpUnit.Text = uu;
        UpSub.Text = Fmt.Alt(n.UpBps);
        UpSpark.Push(n.UpBps);

        SignalRow.Visibility = n.IsWifi ? Visibility.Visible : Visibility.Collapsed;
        if (n.IsWifi)
        {
            SignalBar.FixedBrush = Palette.Signature;
            SignalBar.Value = Math.Max(0, n.SignalPct);
            SignalText.Text = n.SignalPct >= 0 ? $"{n.SignalPct}%" : "—";
            Info1.Text = string.IsNullOrEmpty(n.Ssid) ? n.Description : n.Ssid;
            Info2.Text = (n.Radio.Length > 0 ? n.Radio + "   " : "") + $"↓ {Fmt.Bytes(n.SessionDownBytes)}   ↑ {Fmt.Bytes(n.SessionUpBytes)}";
        }
        else
        {
            Info1.Text = n.Description;
            Info2.Text = $"Session   ↓ {Fmt.Bytes(n.SessionDownBytes)}   ↑ {Fmt.Bytes(n.SessionUpBytes)}";
        }
    }
}
