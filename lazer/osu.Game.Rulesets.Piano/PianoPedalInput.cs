using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Commons.Music.Midi;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Input.Handlers.Midi;
using osu.Framework.Logging;
using osu.Framework.Platform;

namespace osu.Game.Rulesets.Piano;

// The framework emits note events only. Listen to the ports it already owns so
// exclusive drivers do not need a second connection to the same instrument.
internal sealed class PianoPedalInput : IDisposable
{
    private readonly InputKey key;
    private readonly Dictionary<IMidiInput, Controller> inputs = new();
    private bool keyDown;
    private long nextRefresh;
    private bool unavailable;
    internal bool Enabled { get; private set; }

    internal PianoPedalInput(PianoProfile profile)
    {
        if (profile.PedalKey is string name && !profile.UsesInput(name))
            key = Enum.Parse<InputKey>(name);
    }

    internal bool Down
    {
        get
        {
            if (!Enabled) return false;
            if (keyDown) return true;
            foreach (var controller in inputs.Values)
                if (controller.Down) return true;
            return false;
        }
    }

    internal bool Handle(UIEvent e)
    {
        if (!Enabled || key == InputKey.None) return false;
        switch (e)
        {
            case KeyDownEvent press when KeyCombination.FromKey(press.Key) == key:
                keyDown = true;
                return true;
            case KeyUpEvent release when KeyCombination.FromKey(release.Key) == key:
                keyDown = false;
                return true;
        }
        return false;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "openedDevices")]
    private static extern ref Dictionary<string, IMidiInput> devices(MidiHandler handler);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "openedDevicesLock")]
    private static extern ref SemaphoreSlim deviceLock(MidiHandler handler);

    internal void Update(GameHost? host, bool enabled)
    {
        Enabled = enabled;
        if (!enabled)
        {
            keyDown = false;
            if (inputs.Count > 0) connect([]);
            nextRefresh = 0;
            return;
        }
        if (host == null || unavailable || Environment.TickCount64 < nextRefresh) return;
        try
        {
            var handler = host.AvailableInputHandlers.OfType<MidiHandler>().FirstOrDefault();
            if (handler == null || !handler.Enabled.Value)
                connect([]);
            else
            {
                var gate = deviceLock(handler);
                if (!gate.Wait(0)) return;
                IMidiInput[] ports;
                try { ports = devices(handler).Values.ToArray(); }
                finally { gate.Release(); }
                connect(ports);
            }
            nextRefresh = Environment.TickCount64 + 500;
        }
        catch (Exception ex) when (ex is MissingFieldException or ObjectDisposedException)
        {
            unavailable = true;
            connect([]);
            Logger.Error(ex, "MIDI pedal input unavailable. The configured keyboard key can still sustain notes.");
        }
    }

    private void connect(IMidiInput[] ports)
    {
        foreach (var port in inputs.Keys.Where(p => !ports.Contains(p)).ToArray())
        {
            port.MessageReceived -= inputs[port].Receive;
            inputs.Remove(port);
        }
        foreach (var port in ports)
        {
            if (inputs.ContainsKey(port)) continue;
            var controller = new Controller();
            inputs.Add(port, controller);
            port.MessageReceived += controller.Receive;
        }
    }

    public void Dispose() => Update(null, false);

    // Per-port running status survives packet boundaries. Only the channel
    // mask crosses from the MIDI callback to the game thread.
    internal sealed class Controller
    {
        private int status;
        private int control = -1;
        private volatile int channels;
        internal bool Down => channels != 0;

        internal void Receive(object? sender, MidiReceivedEventArgs message)
        {
            foreach (byte value in message.Data.AsSpan(message.Start, message.Length))
            {
                if (value >= 0xf8)
                {
                    if (value == 0xff) channels = 0;
                    continue;
                }
                if (value >= 0x80)
                {
                    status = value;
                    control = -1;
                    continue;
                }
                if ((status & 0xf0) != 0xb0) continue;
                if (control < 0)
                {
                    control = value;
                    continue;
                }
                int bit = 1 << (status & 15);
                if (control == 64 && value >= 64) channels |= bit;
                else if (control is 64 or 121) channels &= ~bit;
                control = -1;
            }
        }
    }
}
