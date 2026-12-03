"""Đo độ trễ suy luận (1 ảnh, đồng bộ) trên CPU và iGPU Intel nếu có.

    uv run python -m bench.latency [--threads 2] [--iters 200] [--out bench/results/x.json]

So các tổ hợp mà docs/tech/03 và TUY-117 cần chọn:
  - ONNX Runtime CPU EP          (fallback ở quán)
  - ONNX Runtime + OpenVINO EP   (đường chính trong C#)
  - OpenVINO runtime trực tiếp   (tương đương API C; dùng IR model.xml)
cho FP32 và INT8, và FP16 trên GPU. Chỉ đo GPU khi là iGPU Intel; GPU khác (vd card NVIDIA
OpenVINO thấy qua OpenCL) bị bỏ qua và ghi lý do. `--threads` giới hạn số luồng để giả lập
việc chừa CPU cho phần mềm bán hàng.
"""

from __future__ import annotations

import argparse
import json
import platform
import socket
import statistics
import time
from datetime import datetime
from pathlib import Path

import numpy as np
import onnxruntime as ort
import openvino as ov

import cv2

from apgr.common import (MODELS_DIR, REFERENCE_DIR, RESEARCH_DIR, letterbox, list_images,
                         nms_postprocess, osnet_tensor, read_meta, tool_versions, yolox_tensor)
from quantize.ptq import compare_dets

MODELS = {"yolox-tiny": "yolox-tiny-coco", "osnet-x0_25": "osnet-x0_25-msmt17"}


def cpu_name() -> str:
    try:
        for line in Path("/proc/cpuinfo").read_text().splitlines():
            if line.startswith("model name"):
                return line.split(":", 1)[1].strip()
    except OSError:
        pass
    return platform.processor()


def intel_igpus(core: ov.Core) -> tuple[list[str], list[str]]:
    """Trả (danh sách iGPU Intel, ghi chú cho GPU bị bỏ qua hoặc vắng mặt)."""
    found, notes = [], []
    for dev in core.available_devices:
        if not dev.startswith("GPU"):
            continue
        name = core.get_property(dev, "FULL_DEVICE_NAME")
        dtype = str(core.get_property(dev, "DEVICE_TYPE"))
        if "Intel" in name and "integrated" in dtype.lower():
            found.append(dev)
        else:
            notes.append(f"{dev} = {name} ({dtype}): không phải iGPU Intel, bỏ qua")
    if not found:
        notes.append("Không thấy iGPU Intel qua OpenVINO. Trên Linux cần driver OpenCL/Level Zero của "
                     "Intel (gói intel-opencl-icd) và user thuộc nhóm render; trên Windows driver đồ họa Intel là đủ.")
    return found, notes


def timeit(fn, warmup: int, iters: int) -> dict:
    t0 = time.perf_counter()
    fn()
    first = (time.perf_counter() - t0) * 1e3
    for _ in range(warmup):
        fn()
    xs = []
    for _ in range(iters):
        t = time.perf_counter()
        fn()
        xs.append((time.perf_counter() - t) * 1e3)
    xs.sort()
    return {"first_ms": round(first, 2), "p50_ms": round(statistics.median(xs), 2),
            "p90_ms": round(xs[int(0.9 * (len(xs) - 1))], 2), "mean_ms": round(statistics.fmean(xs), 2)}


def ort_session(path: Path, provider: str, device: str | None, threads: int | None):
    so = ort.SessionOptions()
    if threads:
        so.intra_op_num_threads = threads
        so.inter_op_num_threads = 1
    if provider == "CPUExecutionProvider":
        so.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_ALL
        return ort.InferenceSession(str(path), so, providers=[provider])
    opts = {"device_type": device}
    if threads and device == "CPU":
        opts["num_of_threads"] = str(threads)
    so.graph_optimization_level = ort.GraphOptimizationLevel.ORT_DISABLE_ALL  # để OpenVINO tự tối ưu
    return ort.InferenceSession(str(path), so, providers=[provider], provider_options=[opts])


def sample_input(short: str):
    """Ảnh thật để vừa đo vừa kiểm đúng: ảnh tham chiếu đầu tiên (YOLOX) hoặc crop người đầu tiên (OSNet)."""
    img_path = list_images(REFERENCE_DIR / "images")[0]
    if short == "yolox-tiny":
        lb_img, lb = letterbox(cv2.imread(str(img_path)))
        return yolox_tensor(lb_img), lb
    crop = cv2.cvtColor(cv2.imread(str(REFERENCE_DIR / "out" / f"{img_path.stem}.crop0.png")), cv2.COLOR_BGR2RGB)
    return osnet_tensor(crop), None


def check(short: str, out: np.ndarray, base: np.ndarray, lb) -> str:
    """So với FP32 trên ORT CPU EP. YOLOX: số detection khớp IoU>=0.5; OSNet: cosine."""
    if short == "yolox-tiny":
        a, b = nms_postprocess(base, lb), nms_postprocess(out, lb)
        return f"{compare_dets(a, b)}/{len(a)} det"
    return f"cos {float((out.reshape(-1) * base.reshape(-1)).sum()):.3f}"


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--version", default="0.1.0")
    ap.add_argument("--threads", type=int, default=0, help="0 = để runtime tự chọn")
    ap.add_argument("--warmup", type=int, default=20)
    ap.add_argument("--iters", type=int, default=200)
    ap.add_argument("--models", nargs="*", default=list(MODELS))
    ap.add_argument("--out", type=Path)
    args = ap.parse_args()
    threads = args.threads or None

    core = ov.Core()
    igpus, gpu_notes = intel_igpus(core)
    rows = []

    for short in args.models:
        x, lb = sample_input(short)
        base_dir = MODELS_DIR / MODELS[short] / f"{args.version}-fp32"
        base_sess = ort.InferenceSession(str(base_dir / "model.onnx"), providers=["CPUExecutionProvider"])
        base = base_sess.run(None, {read_meta(base_dir)["input"]["name"]: x})[0]
        for precision in ("fp32", "int8"):
            mdir = MODELS_DIR / MODELS[short] / f"{args.version}-{precision}"
            if not (mdir / "model.onnx").exists():
                print(f"bỏ qua {mdir}: chưa xuất")
                continue
            meta = read_meta(mdir)
            onnx_path, ir_path = mdir / "model.onnx", mdir / "model.xml"
            inp = meta["input"]["name"]

            combos = [("onnxruntime", "CPUExecutionProvider", "CPU"),
                      ("onnxruntime", "OpenVINOExecutionProvider", "CPU"),
                      ("openvino", None, "CPU")]
            for g in igpus:
                combos += [("onnxruntime", "OpenVINOExecutionProvider", "GPU"), ("openvino", None, g)]
            for runtime, provider, device in combos:
                try:
                    label_prec = precision
                    if runtime == "openvino":
                        cfg = {"PERFORMANCE_HINT": "LATENCY"}
                        if threads and device == "CPU":
                            cfg["INFERENCE_NUM_THREADS"] = threads
                        if device.startswith("GPU") and precision == "fp32":
                            cfg["INFERENCE_PRECISION_HINT"] = "f16"
                            label_prec = "fp16"
                        compiled = core.compile_model(ir_path, device, cfg)
                        req = compiled.create_infer_request()
                        fn = lambda: req.infer({0: x})  # noqa: E731
                        get = lambda: req.infer({0: x})[0]  # noqa: E731
                        backend = f"OpenVINO {device}"
                    else:
                        sess = ort_session(onnx_path, provider, device, threads)
                        fn = lambda: sess.run(None, {inp: x})  # noqa: E731
                        get = lambda: sess.run(None, {inp: x})[0]  # noqa: E731
                        backend = "ORT CPU EP" if provider == "CPUExecutionProvider" else f"ORT OpenVINO EP {device}"
                        if device == "GPU" and precision == "fp32":
                            label_prec = "fp16 (GPU mặc định)"
                    r = timeit(fn, args.warmup, args.iters)
                    ok = check(short, np.asarray(get()), base, lb)
                    rows.append({"model": short, "precision": label_prec, "backend": backend, **r,
                                 "vs_fp32_ort_cpu": ok})
                    print(f"{short:12s} {label_prec:8s} {backend:22s} p50 {r['p50_ms']:7.2f} ms  "
                          f"p90 {r['p90_ms']:7.2f} ms  {ok}")
                except Exception as e:  # noqa: BLE001 - một tổ hợp lỗi không được làm hỏng cả lần đo
                    msg = str(e).strip().splitlines()[0][:200]
                    rows.append({"model": short, "precision": precision, "backend": f"{runtime} {device}",
                                 "error": msg})
                    print(f"{short:12s} {precision:8s} {runtime} {device}: LỖI {msg}")

    result = {"host": socket.gethostname(), "cpu": cpu_name(), "time": datetime.now().isoformat(timespec="seconds"),
              "threads": threads or "auto", "iters": args.iters, "ov_devices": core.available_devices,
              "gpu_notes": gpu_notes, "tools": tool_versions(), "rows": rows}
    out = args.out or RESEARCH_DIR / "bench" / "results" / f"{result['host']}-t{threads or 'auto'}.json"
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    for n in gpu_notes:
        print("GPU:", n)
    print(f"Đã ghi {out}")


if __name__ == "__main__":
    main()
