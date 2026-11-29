using MiniFaner.Core.Engine;

namespace MiniFaner.App.Controls;

public sealed class HistoryBuffer
{
    readonly double[] _temperature;
    readonly double[] _rpm;
    readonly double[] _duty;
    readonly object _sync = new();
    int _count;
    int _start;

    public HistoryBuffer(int capacity = 150)
    {
        Capacity = Math.Max(10, capacity);
        _temperature = new double[Capacity];
        _rpm = new double[Capacity];
        _duty = new double[Capacity];
    }

    public int Capacity { get; }

    public event Action? Changed;

    public void Add(FanState state)
    {
        lock (_sync)
        {
            int index = (_start + _count) % Capacity;
            if (_count == Capacity)
            {
                _start = (_start + 1) % Capacity;
                index = (_start + _count - 1) % Capacity;
            }
            else
            {
                _count++;
            }

            _temperature[index] = state.Temp;
            _rpm[index] = state.Rpm;
            _duty[index] = state.Duty;
        }

        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_sync)
        {
            _count = 0;
            _start = 0;
        }

        Changed?.Invoke();
    }

    public (double[] Temperature, double[] Rpm, double[] Duty) Snapshot()
    {
        lock (_sync)
        {
            double[] temperature = new double[_count];
            double[] rpm = new double[_count];
            double[] duty = new double[_count];
            for (int index = 0; index < _count; index++)
            {
                int source = (_start + index) % Capacity;
                temperature[index] = _temperature[source];
                rpm[index] = _rpm[source];
                duty[index] = _duty[source];
            }

            return (temperature, rpm, duty);
        }
    }
}
