using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The regiments' distance fields rebuilt in parallel. While marching and charging, each regiment asks for
    /// its fields again every fraction of a second (a full-map breadth-first search each); those requests are
    /// gathered during the step and run side by side on all the cores at its end, each with its own work queue.
    /// Orders still build theirs at once (the route is planned from them straight away).
    /// </summary>
    public partial class WarSim
    {
        private readonly List<(int offset, int start, bool form)> _fieldReq = new List<(int, int, bool)>();
        private NativeArray<int>[] _fieldQueues;

        /// <summary>The regiment's target field (form = false) or formation field (form = true) from `at`, built at the step's end.</summary>
        private void QueueField(Regiment r, float2 at, bool form)
        {
            var t = SnapWalkable(at);
            int x = math.clamp((int)math.floor(t.x), 0, W - 1), z = math.clamp((int)math.floor(t.y), 0, H - 1);
            int offset = r.Id * W * H;
            _fieldReq.RemoveAll(q => q.form == form && q.offset == offset); // a newer request replaces the older one
            _fieldReq.Add((offset, z * W + x, form));
        }

        private void FlushFields()
        {
            int count = _fieldReq.Count;
            if (count == 0) return;
            if (count == 1)
            {
                var q = _fieldReq[0];
                new FieldJob { Walk = _walk, Out = q.form ? _form : _fields, Queue = _queue, Offset = q.offset, Start = q.start, W = W, H = H }.Run();
                _fieldReq.Clear();
                return;
            }
            int lanes = math.clamp(JobsUtility.JobWorkerCount + 1, 2, 16);
            if (_fieldQueues == null || _fieldQueues.Length < lanes)
            {
                DisposeFields();
                _fieldQueues = new NativeArray<int>[lanes];
                for (int k = 0; k < lanes; k++) _fieldQueues[k] = new NativeArray<int>(W * H, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            var handles = new NativeArray<JobHandle>(lanes, Allocator.Temp);
            for (int i = 0; i < count; i += lanes)
            {
                int n = math.min(lanes, count - i);
                for (int k = 0; k < n; k++)
                {
                    var q = _fieldReq[i + k];
                    handles[k] = new FieldJob
                    {
                        Walk = _walk, Out = q.form ? _form : _fields, Queue = _fieldQueues[k], Offset = q.offset, Start = q.start, W = W, H = H
                    }.Schedule();
                }
                JobHandle.CompleteAll(handles.GetSubArray(0, n));
            }
            handles.Dispose();
            _fieldReq.Clear();
        }

        private void DisposeFields()
        {
            if (_fieldQueues == null) return;
            foreach (var q in _fieldQueues) if (q.IsCreated) q.Dispose();
            _fieldQueues = null;
        }
    }
}
