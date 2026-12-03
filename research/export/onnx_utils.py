"""Xuất torch -> ONNX (opset 17, batch tĩnh 1) rồi kiểm bằng onnxruntime."""

from __future__ import annotations

from pathlib import Path

import numpy as np
import onnx
import onnxruntime as ort
import torch

from apgr.common import ONNX_OPSET


def export_and_check(model: torch.nn.Module, dummy: torch.Tensor, out: Path,
                     input_name: str, output_name: str, atol: float) -> float:
    out.parent.mkdir(parents=True, exist_ok=True)
    model.eval()
    with torch.no_grad():
        ref = model(dummy).numpy()
        torch.onnx.export(model, (dummy,), str(out), input_names=[input_name],
                          output_names=[output_name], opset_version=ONNX_OPSET,
                          do_constant_folding=True, dynamo=False)
    m = onnx.load(str(out))
    onnx.checker.check_model(m)
    sess = ort.InferenceSession(str(out), providers=["CPUExecutionProvider"])
    got = sess.run(None, {input_name: dummy.numpy()})[0]
    diff = float(np.abs(got - ref).max())
    if diff > atol:
        raise SystemExit(f"{out}: ONNX lệch torch {diff:.3g} > {atol}")
    return diff


def save_ir(onnx_path: Path, compress_to_fp16: bool) -> Path:
    """Lưu thêm OpenVINO IR (model.xml/.bin) cạnh model.onnx cho benchmark_app và API C."""
    import openvino as ov

    xml = onnx_path.with_suffix(".xml")
    ov.save_model(ov.convert_model(str(onnx_path)), str(xml), compress_to_fp16=compress_to_fp16)
    return xml
