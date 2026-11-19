using Unity.Collections;

namespace HordeSimulator.ECS
{
    /// <summary>Small binary min-heap of (priority, index) pairs. Burst friendly, lazy-deletion use.</summary>
    public struct MinHeap
    {
        private NativeList<float> _keys;
        private NativeList<int> _values;

        public MinHeap(int capacity, Allocator allocator)
        {
            _keys = new NativeList<float>(capacity, allocator);
            _values = new NativeList<int>(capacity, allocator);
        }

        public int Count => _keys.Length;

        public void Push(float key, int value)
        {
            _keys.Add(key);
            _values.Add(value);
            int i = _keys.Length - 1;
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (_keys[parent] <= _keys[i]) break;
                Swap(i, parent);
                i = parent;
            }
        }

        public void Pop(out float key, out int value)
        {
            key = _keys[0];
            value = _values[0];
            int last = _keys.Length - 1;
            _keys[0] = _keys[last];
            _values[0] = _values[last];
            _keys.RemoveAt(last);
            _values.RemoveAt(last);

            int n = _keys.Length;
            int i = 0;
            while (true)
            {
                int l = 2 * i + 1;
                int r = l + 1;
                int smallest = i;
                if (l < n && _keys[l] < _keys[smallest]) smallest = l;
                if (r < n && _keys[r] < _keys[smallest]) smallest = r;
                if (smallest == i) break;
                Swap(i, smallest);
                i = smallest;
            }
        }

        private void Swap(int a, int b)
        {
            float k = _keys[a]; _keys[a] = _keys[b]; _keys[b] = k;
            int v = _values[a]; _values[a] = _values[b]; _values[b] = v;
        }

        public void Dispose()
        {
            if (_keys.IsCreated) _keys.Dispose();
            if (_values.IsCreated) _values.Dispose();
        }
    }
}
