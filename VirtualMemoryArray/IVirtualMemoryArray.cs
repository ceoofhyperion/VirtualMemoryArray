using System;

namespace VirtualMemorySimulator
{
    public interface IVirtualMemoryArray : IDisposable
    {
        bool IsOpen { get; }
        long ArraySize { get; }
        void Flush();
        void Close();
    }

    public interface IVirtualMemoryArray<T> : IVirtualMemoryArray
    {
        T this[long index] { get; set; }
    }
}