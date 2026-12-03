using System.Runtime.InteropServices;
using Apg.Vision.Native;

namespace Apg.Vision.Inference;

/// <summary>Một mô hình một đầu vào, một đầu ra, batch 1, float32 (YOLOX, OSNet).</summary>
public interface IInferenceBackend : IDisposable
{
    string Description { get; }

    /// <summary>Chạy một lần. <paramref name="output"/> phải đủ chỗ; trả số phần tử đã ghi.</summary>
    int Infer(ReadOnlySpan<float> input, Span<float> output);
}

/// <summary>
/// Backend chính ở quán (docs/tech/03 mục 3.2 v1.2): nạp IR (<c>model.xml</c> + <c>model.bin</c>) bằng API C của OpenVINO,
/// gọi trực tiếp không qua ONNX Runtime. Không an toàn đa luồng: mỗi luồng một instance.
/// </summary>
public sealed unsafe class OpenVinoNativeBackend : IInferenceBackend
{
    private IntPtr _core;
    private IntPtr _model;
    private IntPtr _compiled;
    private IntPtr _request;
    private readonly long[] _inputShape;
    private readonly int _inputSize;

    /// <param name="inferencePrecision">INFERENCE_PRECISION_HINT ("f32", "f16", "bf16"). CPU ARM (Apple Silicon) mặc định f16,
    /// nên kiểm tham chiếu phải ép "f32". Null = để OpenVINO tự chọn.</param>
    public OpenVinoNativeBackend(string modelXml, long[] inputShape, string device = "CPU", int? numThreads = null, string? inferencePrecision = null)
    {
        ArgumentNullException.ThrowIfNull(inputShape);
        OpenVinoNative.EnsureLoaded();
        _inputShape = inputShape;
        _inputSize = (int)inputShape.Aggregate(1L, (a, b) => a * b);
        IntPtr core, model, compiled, request;
        OpenVinoNative.Check(OpenVinoNative.CoreCreate(&core), "ov_core_create");
        _core = core;
        try
        {
            var bin = Path.ChangeExtension(modelXml, ".bin");
            OpenVinoNative.Check(OpenVinoNative.CoreReadModel(core, modelXml, File.Exists(bin) ? bin : null, &model), $"đọc {modelXml}");
            _model = model;
            var props = new List<(string K, string V)> { ("PERFORMANCE_HINT", "LATENCY") };
            if (!string.IsNullOrEmpty(inferencePrecision))
            {
                props.Add(("INFERENCE_PRECISION_HINT", inferencePrecision));
            }

            if (numThreads is > 0)
            {
                props.Add(("INFERENCE_NUM_THREADS", numThreads.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }

            var handles = new List<IntPtr>();
            try
            {
                var arr = stackalloc OpenVinoNative.OvProperty[props.Count];
                for (var i = 0; i < props.Count; i++)
                {
                    var k = Marshal.StringToCoTaskMemUTF8(props[i].K);
                    var v = Marshal.StringToCoTaskMemUTF8(props[i].V);
                    handles.Add(k);
                    handles.Add(v);
                    arr[i] = new OpenVinoNative.OvProperty { Key = k, Value = v };
                }

                OpenVinoNative.Check(OpenVinoNative.CoreCompileModelProps(core, model, device, (nuint)props.Count, arr, &compiled), $"biên dịch cho {device}");
            }
            finally
            {
                handles.ForEach(Marshal.FreeCoTaskMem);
            }

            _compiled = compiled;
            OpenVinoNative.Check(OpenVinoNative.CompiledModelCreateInferRequest(compiled, &request), "tạo infer request");
            _request = request;
            Description = $"OpenVINO {Version()} {device}{(inferencePrecision is null ? "" : "/" + inferencePrecision)} ({Path.GetFileName(Path.GetDirectoryName(modelXml))})";
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public string Description { get; }

    public static string Version()
    {
        OpenVinoNative.EnsureLoaded();
        OpenVinoNative.OvVersion v;
        OpenVinoNative.Check(OpenVinoNative.GetVersion(&v), "ov_get_openvino_version");
        var s = Marshal.PtrToStringUTF8(v.BuildNumber) ?? "?";
        OpenVinoNative.VersionFree(&v);
        return s;
    }

    public static IReadOnlyList<string> AvailableDevices()
    {
        OpenVinoNative.EnsureLoaded();
        IntPtr core;
        OpenVinoNative.Check(OpenVinoNative.CoreCreate(&core), "ov_core_create");
        try
        {
            OpenVinoNative.OvAvailableDevices d;
            OpenVinoNative.Check(OpenVinoNative.CoreGetAvailableDevices(core, &d), "liệt kê thiết bị");
            var list = new List<string>();
            for (nuint i = 0; i < d.Size; i++)
            {
                list.Add(Marshal.PtrToStringUTF8(d.Devices[i]) ?? "?");
            }

            OpenVinoNative.AvailableDevicesFree(&d);
            return list;
        }
        finally
        {
            OpenVinoNative.CoreFree(core);
        }
    }

    public int Infer(ReadOnlySpan<float> input, Span<float> output)
    {
        ObjectDisposedException.ThrowIf(_request == IntPtr.Zero, this);
        if (input.Length != _inputSize)
        {
            throw new ArgumentException($"Đầu vào cần {_inputSize} phần tử, có {input.Length}.", nameof(input));
        }

        IntPtr tensor = IntPtr.Zero, outTensor = IntPtr.Zero;
        OpenVinoNative.OvShape shape;
        fixed (long* dims = _inputShape)
        {
            OpenVinoNative.Check(OpenVinoNative.ShapeCreate(_inputShape.Length, dims, &shape), "ov_shape_create");
        }

        try
        {
            fixed (float* p = input)
            {
                OpenVinoNative.Check(OpenVinoNative.TensorCreateFromHostPtr(OpenVinoNative.ElementF32, shape, p, &tensor), "tạo tensor đầu vào");
                OpenVinoNative.Check(OpenVinoNative.InferRequestSetInputTensorByIndex(_request, 0, tensor), "gán đầu vào");
                OpenVinoNative.Check(OpenVinoNative.InferRequestInfer(_request), "infer");
            }

            OpenVinoNative.Check(OpenVinoNative.InferRequestGetOutputTensorByIndex(_request, 0, &outTensor), "lấy đầu ra");
            nuint n;
            void* data;
            OpenVinoNative.Check(OpenVinoNative.TensorGetSize(outTensor, &n), "kích thước đầu ra");
            OpenVinoNative.Check(OpenVinoNative.TensorData(outTensor, &data), "dữ liệu đầu ra");
            if ((int)n > output.Length)
            {
                throw new ArgumentException($"Đầu ra cần {n} phần tử, bộ đệm có {output.Length}.", nameof(output));
            }

            new ReadOnlySpan<float>(data, (int)n).CopyTo(output);
            return (int)n;
        }
        finally
        {
            if (outTensor != IntPtr.Zero)
            {
                OpenVinoNative.TensorFree(outTensor);
            }

            if (tensor != IntPtr.Zero)
            {
                OpenVinoNative.TensorFree(tensor);
            }

            _ = OpenVinoNative.ShapeFree(&shape);
        }
    }

    public void Dispose()
    {
        if (_request != IntPtr.Zero)
        {
            OpenVinoNative.InferRequestFree(_request);
            _request = IntPtr.Zero;
        }

        if (_compiled != IntPtr.Zero)
        {
            OpenVinoNative.CompiledModelFree(_compiled);
            _compiled = IntPtr.Zero;
        }

        if (_model != IntPtr.Zero)
        {
            OpenVinoNative.ModelFree(_model);
            _model = IntPtr.Zero;
        }

        if (_core != IntPtr.Zero)
        {
            OpenVinoNative.CoreFree(_core);
            _core = IntPtr.Zero;
        }
    }
}
