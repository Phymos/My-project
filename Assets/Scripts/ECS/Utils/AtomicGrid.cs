using System.Runtime.CompilerServices;
using System.Threading;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Lock-free increments into a NativeArray&lt;int&gt; from parallel jobs.
    /// Burst supports System.Threading.Interlocked.
    /// </summary>
    public unsafe struct AtomicGrid
    {
        [NativeDisableUnsafePtrRestriction] private int* _ptr;
        private int _length;

        public AtomicGrid(NativeArray<int> array)
        {
            _ptr = (int*)NativeArrayUnsafeUtility.GetUnsafePtr(array);
            _length = array.Length;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Increment(int index)
        {
            if ((uint)index >= (uint)_length) return 0;
            return Interlocked.Increment(ref _ptr[index]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Add(int index, int value)
        {
            if ((uint)index >= (uint)_length) return 0;
            return Interlocked.Add(ref _ptr[index], value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Read(int index)
        {
            if ((uint)index >= (uint)_length) return 0;
            return _ptr[index];
        }
    }
}
