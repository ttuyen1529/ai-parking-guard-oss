using System.Reflection;
using System.Runtime.InteropServices;

namespace Apg.Vision.Native;

/// <summary>
/// P/Invoke tối thiểu vào API C của OpenVINO (<c>openvino_c</c>, bản 2026.x). Chỉ dùng hàm không variadic
/// (<c>ov_core_compile_model_props</c>), vì .NET không gọi được hàm variadic đúng ABI trên macOS arm64.
/// Thư viện tìm theo thứ tự: biến môi trường <c>APG_OPENVINO_LIB</c> (đường dẫn file), tên chuẩn của hệ
/// (<c>openvino_c.dll</c> cạnh exe trên Windows, <c>libopenvino_c.so</c>), rồi Homebrew trên macOS.
/// </summary>
internal static unsafe partial class OpenVinoNative
{
    public const string Lib = "openvino_c";

    // ov_element_type_e (ov_common.h, 2026.x): DYNAMIC=0, BOOLEAN, BF16, F16, F32...
    public const int ElementF32 = 4;

    static OpenVinoNative() => NativeLibrary.SetDllImportResolver(typeof(OpenVinoNative).Assembly, Resolve);

    /// <summary>Gọi trước lần dùng đầu để resolver được đăng ký (static ctor chạy khi chạm vào lớp).</summary>
    public static void EnsureLoaded() => _ = Lib;

    private static IntPtr Resolve(string name, Assembly asm, DllImportSearchPath? path)
    {
        if (!string.Equals(name, Lib, StringComparison.Ordinal))
        {
            return IntPtr.Zero;
        }

        var env = Environment.GetEnvironmentVariable("APG_OPENVINO_LIB");
        if (!string.IsNullOrEmpty(env) && NativeLibrary.TryLoad(env, out var h))
        {
            return h;
        }

        if (NativeLibrary.TryLoad(name, asm, path, out h))
        {
            return h;
        }

        foreach (var c in new[] { "/opt/homebrew/lib/libopenvino_c.dylib", "/usr/local/lib/libopenvino_c.dylib", "/usr/lib/x86_64-linux-gnu/libopenvino_c.so" })
        {
            if (File.Exists(c) && NativeLibrary.TryLoad(c, out h))
            {
                return h;
            }
        }

        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OvShape
    {
        public long Rank;
        public long* Dims;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OvProperty
    {
        public IntPtr Key;
        public IntPtr Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OvVersion
    {
        public IntPtr BuildNumber;
        public IntPtr Description;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OvAvailableDevices
    {
        public IntPtr* Devices;
        public nuint Size;
    }

    [LibraryImport(Lib, EntryPoint = "ov_get_openvino_version")]
    public static partial int GetVersion(OvVersion* version);

    [LibraryImport(Lib, EntryPoint = "ov_version_free")]
    public static partial void VersionFree(OvVersion* version);

    [LibraryImport(Lib, EntryPoint = "ov_core_create")]
    public static partial int CoreCreate(IntPtr* core);

    [LibraryImport(Lib, EntryPoint = "ov_core_free")]
    public static partial void CoreFree(IntPtr core);

    [LibraryImport(Lib, EntryPoint = "ov_core_get_available_devices")]
    public static partial int CoreGetAvailableDevices(IntPtr core, OvAvailableDevices* devices);

    [LibraryImport(Lib, EntryPoint = "ov_available_devices_free")]
    public static partial void AvailableDevicesFree(OvAvailableDevices* devices);

    [LibraryImport(Lib, EntryPoint = "ov_core_read_model", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int CoreReadModel(IntPtr core, string modelPath, string? binPath, IntPtr* model);

    [LibraryImport(Lib, EntryPoint = "ov_model_free")]
    public static partial void ModelFree(IntPtr model);

    [LibraryImport(Lib, EntryPoint = "ov_core_compile_model_props", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int CoreCompileModelProps(IntPtr core, IntPtr model, string device, nuint numProperties, OvProperty* properties, IntPtr* compiled);

    [LibraryImport(Lib, EntryPoint = "ov_compiled_model_free")]
    public static partial void CompiledModelFree(IntPtr compiled);

    [LibraryImport(Lib, EntryPoint = "ov_compiled_model_create_infer_request")]
    public static partial int CompiledModelCreateInferRequest(IntPtr compiled, IntPtr* request);

    [LibraryImport(Lib, EntryPoint = "ov_infer_request_free")]
    public static partial void InferRequestFree(IntPtr request);

    [LibraryImport(Lib, EntryPoint = "ov_infer_request_set_input_tensor_by_index")]
    public static partial int InferRequestSetInputTensorByIndex(IntPtr request, nuint index, IntPtr tensor);

    [LibraryImport(Lib, EntryPoint = "ov_infer_request_infer")]
    public static partial int InferRequestInfer(IntPtr request);

    [LibraryImport(Lib, EntryPoint = "ov_infer_request_get_output_tensor_by_index")]
    public static partial int InferRequestGetOutputTensorByIndex(IntPtr request, nuint index, IntPtr* tensor);

    [LibraryImport(Lib, EntryPoint = "ov_shape_create")]
    public static partial int ShapeCreate(long rank, long* dims, OvShape* shape);

    [LibraryImport(Lib, EntryPoint = "ov_shape_free")]
    public static partial int ShapeFree(OvShape* shape);

    [LibraryImport(Lib, EntryPoint = "ov_tensor_create_from_host_ptr")]
    public static partial int TensorCreateFromHostPtr(int type, OvShape shape, void* hostPtr, IntPtr* tensor);

    [LibraryImport(Lib, EntryPoint = "ov_tensor_get_shape")]
    public static partial int TensorGetShape(IntPtr tensor, OvShape* shape);

    [LibraryImport(Lib, EntryPoint = "ov_tensor_get_size")]
    public static partial int TensorGetSize(IntPtr tensor, nuint* size);

    [LibraryImport(Lib, EntryPoint = "ov_tensor_data")]
    public static partial int TensorData(IntPtr tensor, void** data);

    [LibraryImport(Lib, EntryPoint = "ov_tensor_free")]
    public static partial void TensorFree(IntPtr tensor);

    [LibraryImport(Lib, EntryPoint = "ov_get_last_err_msg")]
    public static partial IntPtr GetLastErrMsg();

    public static void Check(int status, string what)
    {
        if (status != 0)
        {
            var msg = Marshal.PtrToStringUTF8(GetLastErrMsg());
            throw new OpenVinoException($"{what} thất bại (mã {status}): {msg}");
        }
    }
}

public sealed class OpenVinoException(string message) : Exception(message);
