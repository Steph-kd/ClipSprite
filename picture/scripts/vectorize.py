#!/usr/bin/env python3
"""Vectorize an image inside the ClipSprite picture workspace.

The script is intentionally conservative about filesystem writes:

* outputs must resolve inside E:\\ClipSprite\\picture;
* all temporary files live under E:\\ClipSprite\\picture\\.work;
* Python bytecode writes are disabled;
* TMP/TEMP/TMPDIR, Qt and pip caches are redirected to the run workspace.

Typical use:

    python -B scripts\\vectorize.py ^
        --input "example\\source.jpg" ^
        --output-dir "example" ^
        --name "example" ^
        --preset sticker --overwrite

The default path writes the transparent PNG, SVG and JSON report directly.
The checkerboard preview is opt-in via --checker-preview and is not a required
intermediate.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple

sys.dont_write_bytecode = True

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_PRESET = "sticker"
DEFAULT_VTRACER = ROOT / "tools" / "vtracer.exe"
SCHEMA_VERSION = 1


class WorkflowError(RuntimeError):
    """Expected workflow failure with a user-readable message."""


def utc_now() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="seconds")


def norm_path(path: Path) -> str:
    return os.path.normcase(os.path.abspath(str(path)))


def is_inside(path: Path, root: Path = ROOT) -> bool:
    try:
        return os.path.commonpath([norm_path(path), norm_path(root)]) == norm_path(root)
    except ValueError:
        return False


def root_relative(path: Path) -> str:
    try:
        return path.resolve().relative_to(ROOT.resolve()).as_posix()
    except ValueError:
        return str(path.resolve())


def resolve_user_path(value: Path) -> Path:
    return value.resolve() if value.is_absolute() else (ROOT / value).resolve()


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def validate_name(name: str) -> str:
    cleaned = name.strip()
    if not cleaned:
        raise WorkflowError("--name 不能为空。")
    if cleaned in {".", ".."} or any(char in cleaned for char in '<>:"/\\|?*'):
        raise WorkflowError(f"输出名包含 Windows 非法字符：{cleaned!r}")
    return cleaned


def load_preset(spec: str) -> Tuple[Dict[str, Any], Path]:
    candidate = Path(spec)
    if candidate.suffix.lower() == ".json":
        preset_path = resolve_user_path(candidate)
    else:
        preset_path = (ROOT / "presets" / f"{spec}.json").resolve()

    if not is_inside(preset_path):
        raise WorkflowError(f"预设必须位于工作区内：{preset_path}")
    if not preset_path.is_file():
        raise WorkflowError(f"找不到预设：{preset_path}")

    with preset_path.open("r", encoding="utf-8") as handle:
        data = json.load(handle)
    if not isinstance(data, dict):
        raise WorkflowError(f"预设不是 JSON 对象：{preset_path}")
    return data, preset_path


def ensure_rgb_array(image_path: Path) -> Tuple[Any, Any, Tuple[int, int]]:
    try:
        import numpy as np
        from PIL import Image, ImageOps
    except ImportError as exc:
        raise WorkflowError("需要 Pillow 与 numpy，请先安装相关依赖或切换到已配置的环境运行。") from exc

    with Image.open(image_path) as opened:
        image = ImageOps.exif_transpose(opened)
        rgba = np.asarray(image.convert("RGBA"), dtype=np.uint8)
        rgb = rgba[..., :3].copy()
        alpha = rgba[..., 3].copy()
        width, height = image.size
    return rgb, alpha, (width, height)


def remove_small_components(mask: Any, min_area: int) -> Any:
    if min_area <= 0:
        return mask
    import cv2
    import numpy as np

    count, labels, stats, _ = cv2.connectedComponentsWithStats(
        mask.astype(np.uint8), connectivity=8
    )
    kept = np.zeros(mask.shape, dtype=bool)
    for index in range(1, count):
        if int(stats[index, cv2.CC_STAT_AREA]) >= min_area:
            kept |= labels == index
    return kept


def remove_pale_specks(mask: Any, rgb: Any, params: Dict[str, Any]) -> Any:
    """Drop detached low-chroma light islands left by a soft sticker shadow."""
    min_area = int(params.get("min_pale_component_px", 0))
    if min_area <= 0:
        return mask
    import cv2
    import numpy as np

    max_chroma = int(params.get("pale_chroma_max", 20))
    min_light = int(params.get("pale_min_light", 190))
    count, labels, stats, _ = cv2.connectedComponentsWithStats(
        mask.astype(np.uint8), connectivity=8
    )
    kept = mask.copy()
    rgb_i16 = rgb.astype(np.int16, copy=False)
    for index in range(1, count):
        area = int(stats[index, cv2.CC_STAT_AREA])
        if area >= min_area:
            continue
        pixels = rgb_i16[labels == index]
        if pixels.size == 0:
            continue
        mean_rgb = pixels.mean(axis=0)
        mean_chroma = float(mean_rgb.max() - mean_rgb.min())
        mean_light = float(mean_rgb.max())
        if mean_chroma <= max_chroma and mean_light >= min_light:
            kept[labels == index] = False
    return kept


def object_mask(rgb: Any, params: Dict[str, Any]) -> Any:
    """Build a saturated/dark/cream object mask while rejecting neutral shadow."""
    import cv2
    import numpy as np
    from scipy import ndimage

    rgb_u8 = rgb.astype(np.uint8, copy=False)
    red = rgb_u8[..., 0].astype(np.int16)
    green = rgb_u8[..., 1].astype(np.int16)
    blue = rgb_u8[..., 2].astype(np.int16)
    maximum = rgb_u8.max(axis=2).astype(np.int16)
    minimum = rgb_u8.min(axis=2).astype(np.int16)
    chroma = maximum - minimum

    colored = chroma >= int(params.get("colored_chroma", 26))
    dark = maximum <= int(params.get("dark_max", 190))
    warm_cream = (
        (chroma >= int(params.get("cream_chroma", 10)))
        & (red >= green)
        & (green >= blue)
        & (minimum >= int(params.get("cream_min", 200)))
        & (maximum < 255)
    )
    mask = colored | dark | warm_cream

    close_size = int(params.get("close_kernel", 3))
    if close_size > 1:
        kernel = np.ones((close_size, close_size), dtype=np.uint8)
        mask = cv2.morphologyEx(mask.astype(np.uint8), cv2.MORPH_CLOSE, kernel).astype(bool)

    if bool(params.get("fill_holes", True)):
        mask = ndimage.binary_fill_holes(mask)

    mask = remove_pale_specks(mask, rgb, params)
    mask = remove_small_components(mask, int(params.get("min_component_px", 6)))
    erode_px = int(params.get("edge_erode_px", 0))
    if erode_px > 0:
        kernel = np.ones((2 * erode_px + 1, 2 * erode_px + 1), dtype=np.uint8)
        mask = cv2.erode(mask.astype(np.uint8), kernel, iterations=1).astype(bool)
    return mask


def connected_background_mask(rgb: Any, params: Dict[str, Any]) -> Any:
    """Remove near-white pixels connected to an image border."""
    import numpy as np
    from scipy import ndimage

    rgb_u8 = rgb.astype(np.uint8, copy=False)
    maximum = rgb_u8.max(axis=2).astype(np.int16)
    minimum = rgb_u8.min(axis=2).astype(np.int16)
    chroma = maximum - minimum
    candidate = (
        (minimum >= int(params.get("white_min", 236)))
        & (chroma <= int(params.get("white_chroma", 16)))
    )
    labels, count = ndimage.label(candidate)
    if count == 0:
        return np.ones(candidate.shape, dtype=bool)

    border_ids = np.unique(
        np.concatenate((labels[0, :], labels[-1, :], labels[:, 0], labels[:, -1]))
    )
    border_ids = border_ids[border_ids != 0]
    background = np.isin(labels, border_ids)
    return ~background


def make_alpha(rgb: Any, source_alpha: Any, params: Dict[str, Any]) -> Tuple[Any, str]:
    import numpy as np

    if source_alpha.size and int(source_alpha.min()) < 250:
        return source_alpha.copy(), "source-alpha"

    mode = str(params.get("mode", "object")).lower()
    if mode == "none":
        return np.full(rgb.shape[:2], 255, dtype=np.uint8), mode
    if mode == "object":
        mask = object_mask(rgb, params)
        return np.where(mask, 255, 0).astype(np.uint8), mode
    if mode == "connected":
        mask = connected_background_mask(rgb, params)
        return np.where(mask, 255, 0).astype(np.uint8), mode
    raise WorkflowError(f"未知背景模式：{mode}")


def run_vtracer(
    vtracer: Path,
    input_png: Path,
    output_svg: Path,
    trace: Dict[str, Any],
    run_dir: Path,
) -> str:
    command: List[str] = [str(vtracer)]

    scalar_options = [
        ("preset", "--preset"),
        ("clustering", "--clustering"),
        ("hierarchical", "--hierarchical"),
        ("mode", "--mode"),
        ("filter_speckle", "--filter-speckle"),
        ("color_precision", "--color-precision"),
        ("gradient_step", "--gradient-step"),
        ("simplify", "--simplify"),
        ("max_colors", "--max-colors"),
        ("optimize", "--optimize"),
        ("path_precision", "--path-precision"),
        ("threshold", "--threshold"),
        ("watershed_detail", "--watershed-detail"),
    ]
    for key, option in scalar_options:
        value = trace.get(key)
        if value is not None and value != "":
            command.extend([option, str(value)])

    command.extend([str(input_png), str(output_svg)])

    env = os.environ.copy()
    env.update(
        {
            "PYTHONUTF8": "1",
            "PYTHONIOENCODING": "utf-8",
            "PYTHONDONTWRITEBYTECODE": "1",
            "TMP": str(run_dir),
            "TEMP": str(run_dir),
            "TMPDIR": str(run_dir),
            "XDG_CACHE_HOME": str(run_dir / "cache"),
            "QT_QPA_PLATFORM": "offscreen",
        }
    )
    try:
        result = subprocess.run(
            command,
            cwd=str(run_dir),
            env=env,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=180,
        )
    except subprocess.TimeoutExpired as exc:
        raise WorkflowError("VTracer 超过 180 秒未完成，已中止。") from exc
    transcript = "\n".join(
        part.strip() for part in (result.stdout, result.stderr) if part.strip()
    )
    if result.returncode != 0:
        raise WorkflowError(
            "VTracer 失败。\n命令：" + " ".join(command) + "\n" + transcript
        )
    if not output_svg.is_file() or output_svg.stat().st_size == 0:
        raise WorkflowError("VTracer 未生成有效 SVG。\n" + transcript)
    return transcript


def render_svg(svg_path: Path, png_path: Path, width: int, height: int, scale: float) -> None:
    os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")
    try:
        from PyQt5.QtCore import QSize, Qt
        from PyQt5.QtGui import QGuiApplication, QImage, QPainter
        from PyQt5.QtSvg import QSvgRenderer
    except ImportError as exc:
        raise WorkflowError("渲染透明 PNG 需要 PyQt5。") from exc

    app = QGuiApplication.instance()
    if app is None:
        app = QGuiApplication([])
    renderer = QSvgRenderer(str(svg_path))
    if not renderer.isValid():
        raise WorkflowError(f"Qt 无法解析 SVG：{svg_path}")

    out_size = QSize(max(1, int(round(width * scale))), max(1, int(round(height * scale))))
    image = QImage(out_size, QImage.Format_ARGB32_Premultiplied)
    image.fill(Qt.transparent)
    painter = QPainter(image)
    painter.setRenderHint(QPainter.Antialiasing, True)
    painter.setRenderHint(QPainter.SmoothPixmapTransform, True)
    renderer.render(painter)
    painter.end()
    if not image.save(str(png_path), "PNG"):
        raise WorkflowError(f"无法写出 PNG：{png_path}")


def make_checker_preview(
    png_path: Path,
    checker_path: Path,
    max_px: int,
    tile: int,
) -> None:
    import numpy as np
    from PIL import Image

    image = Image.open(png_path).convert("RGBA")
    if max(image.size) > max_px:
        ratio = max_px / float(max(image.size))
        image = image.resize(
            (max(1, int(image.width * ratio)), max(1, int(image.height * ratio))),
            Image.Resampling.LANCZOS,
        )

    width, height = image.size
    y, x = np.indices((height, width))
    light = ((x // max(1, tile)) + (y // max(1, tile))) % 2 == 0
    checker = np.empty((height, width, 4), dtype=np.uint8)
    checker[..., :3] = 255
    checker[light, :3] = 222
    checker[..., 3] = 255
    background = Image.fromarray(checker)
    preview = Image.alpha_composite(background, image).convert("RGB")
    preview.save(checker_path, "PNG")


def validate_svg(svg_path: Path, width: int, height: int) -> Dict[str, Any]:
    tree = ET.parse(svg_path)
    root = tree.getroot()
    path_count = 0
    white_full_canvas_rects = 0
    for element in root.iter():
        tag = element.tag.rsplit("}", 1)[-1]
        if tag == "path":
            path_count += 1
        elif tag == "rect":
            rect_width = element.get("width")
            rect_height = element.get("height")
            fill = (element.get("fill") or "").upper()
            if (
                rect_width not in {None, "100%", str(width)}
                or rect_height not in {None, "100%", str(height)}
            ):
                continue
            if fill in {"#FFFFFF", "#FFF", "WHITE", "RGB(255,255,255)"}:
                white_full_canvas_rects += 1

    return {
        "parse_ok": True,
        "path_count": path_count,
        "white_full_canvas_rects": white_full_canvas_rects,
        "root_width": root.get("width"),
        "root_height": root.get("height"),
    }


def image_metrics(source_rgb: Any, png_path: Path) -> Dict[str, Any]:
    import numpy as np
    from PIL import Image

    rendered = np.asarray(Image.open(png_path).convert("RGBA"), dtype=np.float32)
    alpha = rendered[..., 3:4] / 255.0
    composited = rendered[..., :3] * alpha + 255.0 * (1.0 - alpha)
    source = source_rgb.astype(np.float32, copy=False)
    difference = np.abs(source - composited)
    alpha_u8 = rendered[..., 3]
    corners = [
        int(alpha_u8[0, 0]),
        int(alpha_u8[0, -1]),
        int(alpha_u8[-1, 0]),
        int(alpha_u8[-1, -1]),
    ]
    return {
        "approx_mae_rgb": round(float(difference.mean()), 4),
        "approx_rmse_rgb": round(float(np.sqrt((difference * difference).mean())), 4),
        "alpha_coverage": round(float((alpha_u8 > 0).mean()), 6),
        "alpha_min": int(alpha_u8.min()),
        "alpha_max": int(alpha_u8.max()),
        "corner_alpha": corners,
    }


def write_json_atomic(payload: Dict[str, Any], destination: Path, temp_dir: Path) -> None:
    temporary = temp_dir / (destination.name + ".tmp")
    with temporary.open("w", encoding="utf-8", newline="\n") as handle:
        json.dump(payload, handle, ensure_ascii=False, indent=2)
        handle.write("\n")
    os.replace(str(temporary), str(destination))


def output_paths(
    output_dir: Path, name: str, checker_preview: bool = False
) -> Dict[str, Path]:
    paths = {
        "svg": output_dir / f"{name}.svg",
        "png": output_dir / f"{name}.png",
        "report": output_dir / f"{name}_report.json",
    }
    if checker_preview:
        paths["checker"] = output_dir / f"{name}_checker.png"
    return paths


def parse_args(argv: Optional[List[str]] = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="在 E:\\ClipSprite\\picture 内把位图追踪成透明底 SVG。"
    )
    parser.add_argument("--input", required=True, type=Path, help="输入图片路径")
    parser.add_argument("--output-dir", required=True, type=Path, help="输出目录，必须位于工作区")
    parser.add_argument("--name", default=None, help="输出文件主名，默认取输入文件名")
    parser.add_argument("--preset", default=DEFAULT_PRESET, help="预设名称或预设 JSON 路径")
    parser.add_argument(
        "--background",
        choices=("preset", "object", "connected", "none"),
        default="preset",
        help="覆盖预设的背景处理模式",
    )
    parser.add_argument("--mask-chroma", type=int, default=None, help="覆盖彩色阈值")
    parser.add_argument("--mask-dark", type=int, default=None, help="覆盖暗色阈值")
    parser.add_argument("--mask-close", type=int, default=None, help="覆盖闭运算核大小")
    parser.add_argument("--edge-erode", type=int, default=None, help="遮罩向内收缩像素")
    parser.add_argument("--vtracer", type=Path, default=DEFAULT_VTRACER, help="VTracer 可执行文件")
    parser.add_argument("--scale", type=float, default=1.0, help="PNG 输出缩放")
    parser.add_argument("--overwrite", action="store_true", help="覆盖已有同名输出")
    parser.add_argument(
        "--checker-preview",
        action="store_true",
        help="额外生成棋盘格预览；默认不生成，仅排查边缘时使用",
    )
    parser.add_argument("--keep-work", action="store_true", help="保留 .work 临时目录")
    parser.add_argument("--allow-external-input", action="store_true", help="允许只读工作区外的输入图片")
    return parser.parse_args(argv)


def main(argv: Optional[List[str]] = None) -> int:
    args = parse_args(argv)
    started = time.time()
    run_dir: Optional[Path] = None

    input_path = resolve_user_path(args.input)
    if not input_path.is_file():
        raise WorkflowError(f"输入图片不存在：{input_path}")
    if not is_inside(input_path) and not args.allow_external_input:
        raise WorkflowError(
            "输入图片必须位于工作区内。先把图片复制到 E:\\ClipSprite\\picture 下的作业目录，"
            "或显式使用 --allow-external-input。"
        )

    output_dir = resolve_user_path(args.output_dir)
    if not is_inside(output_dir):
        raise WorkflowError(f"输出目录越界，拒绝写入：{output_dir}")
    output_dir.mkdir(parents=True, exist_ok=True)

    preset, preset_path = load_preset(args.preset)
    background = dict(preset.get("background", {}))
    if args.background != "preset":
        background["mode"] = args.background
    if args.mask_chroma is not None:
        background["colored_chroma"] = args.mask_chroma
    if args.mask_dark is not None:
        background["dark_max"] = args.mask_dark
    if args.mask_close is not None:
        background["close_kernel"] = args.mask_close
    if args.edge_erode is not None:
        background["edge_erode_px"] = args.edge_erode

    name = validate_name(args.name or input_path.stem)
    outputs = output_paths(output_dir, name, args.checker_preview)
    if not args.overwrite:
        existing = [path.name for path in outputs.values() if path.exists()]
        if existing:
            raise WorkflowError(
                "以下输出已存在，使用 --overwrite 才会替换：" + "、".join(existing)
            )

    vtracer = args.vtracer.resolve() if args.vtracer.is_absolute() else (ROOT / args.vtracer).resolve()
    if not vtracer.is_file():
        raise WorkflowError(f"找不到 VTracer：{vtracer}")

    work_root = (ROOT / ".work").resolve()
    if not is_inside(work_root):
        raise WorkflowError("内部错误：临时目录越界。")
    work_root.mkdir(parents=True, exist_ok=True)
    tempfile.tempdir = str(work_root)
    run_dir = Path(
        tempfile.mkdtemp(prefix=f"{name}-{os.getpid()}-", dir=str(work_root))
    ).resolve()
    if not is_inside(run_dir):
        raise WorkflowError("内部错误：运行临时目录越界。")

    os.environ.update(
        {
            "PYTHONUTF8": "1",
            "PYTHONIOENCODING": "utf-8",
            "PYTHONDONTWRITEBYTECODE": "1",
            "TMP": str(run_dir),
            "TEMP": str(run_dir),
            "TMPDIR": str(run_dir),
            "XDG_CACHE_HOME": str(run_dir / "cache"),
            "QT_QPA_PLATFORM": "offscreen",
        }
    )

    try:
        import numpy as np
        from PIL import Image

        source_rgb, source_alpha, (width, height) = ensure_rgb_array(input_path)
        alpha, alpha_mode = make_alpha(source_rgb, source_alpha, background)
        prepared_rgb = source_rgb.copy()
        prepared_rgb[alpha == 0] = 255
        rgba = np.dstack((prepared_rgb, alpha))
        prepared_png = run_dir / "prepared.png"
        Image.fromarray(rgba).save(prepared_png)

        trace_svg = run_dir / "trace.svg"
        transcript = run_vtracer(
            vtracer,
            prepared_png,
            trace_svg,
            dict(preset.get("trace", {})),
            run_dir,
        )

        temp_png = run_dir / "output.png"
        render_svg(trace_svg, temp_png, width, height, max(0.01, float(args.scale)))
        temp_checker: Optional[Path] = None
        if args.checker_preview:
            render = dict(preset.get("render", {}))
            temp_checker = run_dir / "checker.png"
            make_checker_preview(
                temp_png,
                temp_checker,
                int(render.get("preview_max_px", 1600)),
                int(render.get("checker_size", 24)),
            )

        svg_check = validate_svg(trace_svg, width, height)
        metrics = image_metrics(source_rgb, temp_png)
        checks: List[Dict[str, Any]] = [
            {"name": "svg_parse", "ok": bool(svg_check["parse_ok"])},
            {
                "name": "no_white_full_canvas_rect",
                "ok": svg_check["white_full_canvas_rects"] == 0,
            },
            {"name": "has_vector_paths", "ok": svg_check["path_count"] > 0},
            {
                "name": "transparent_alpha",
                "ok": 0.0 < metrics["alpha_coverage"] < 1.0,
            },
            {
                "name": "transparent_corners",
                "ok": all(value == 0 for value in metrics["corner_alpha"]),
            },
            {
                "name": "color_approximation",
                "ok": metrics["approx_mae_rgb"] <= 10.0,
            },
        ]
        warnings: List[str] = []
        for check in checks:
            if not check["ok"]:
                warnings.append(f"未通过检查：{check['name']}")
        if not all(check["ok"] for check in checks):
            if any(
                check["name"] == "transparent_corners" and not check["ok"]
                for check in checks
            ):
                warnings.append(
                    "四角不透明可能表示背景未被移除；请检查透明 PNG，"
                    "或加 --checker-preview 生成排查预览。"
                )
            if metrics["approx_mae_rgb"] > 10.0:
                warnings.append("颜色误差偏大，建议改用更细的绘制预设或提高颜色精度。")

        if args.overwrite:
            for key in outputs:
                destination = outputs[key]
                if destination.exists():
                    destination.unlink()
        elif any(path.exists() for path in outputs.values()):
            raise WorkflowError("输出在运行期间被创建，已中止。")

        os.replace(str(trace_svg), str(outputs["svg"]))
        os.replace(str(temp_png), str(outputs["png"]))
        if temp_checker is not None:
            os.replace(str(temp_checker), str(outputs["checker"]))

        report = {
            "schema_version": SCHEMA_VERSION,
            "status": "ok" if not warnings else "review",
            "created_at": utc_now(),
            "duration_seconds": round(time.time() - started, 3),
            "input": {
                "path": root_relative(input_path),
                "sha256": sha256_file(input_path),
                "width": width,
                "height": height,
            },
            "preset": {
                "name": preset.get("name", args.preset),
                "path": root_relative(preset_path),
                "background_mode": alpha_mode,
                "trace": preset.get("trace", {}),
                "effective_background": background,
            },
            "checker_preview": bool(args.checker_preview),
            "outputs": {
                key: {
                    "path": root_relative(path),
                    "bytes": path.stat().st_size if path.exists() else None,
                }
                for key, path in outputs.items()
                if key != "report"
            },
            "report_path": root_relative(outputs["report"]),
            "metrics": {
                **metrics,
                "svg_path_count": svg_check["path_count"],
                "svg_width": svg_check["root_width"],
                "svg_height": svg_check["root_height"],
            },
            "checks": checks,
            "warnings": warnings,
            "vtracer_transcript": transcript,
        }
        write_json_atomic(report, outputs["report"], run_dir)

        print(f"完成：{outputs['svg']}")
        print(f"透明 PNG：{outputs['png']}")
        if "checker" in outputs:
            print(f"棋盘格预览：{outputs['checker']}")
        print(f"报告：{outputs['report']}")
        if warnings:
            print("需要复核：")
            for warning in warnings:
                print(f"  - {warning}")
            return 2
        return 0
    finally:
        if run_dir is not None and run_dir.exists():
            if args.keep_work:
                print(f"临时目录保留：{run_dir}")
            else:
                shutil.rmtree(run_dir, ignore_errors=True)
                try:
                    work_root.rmdir()
                except OSError:
                    pass


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except WorkflowError as error:
        print(f"错误：{error}", file=sys.stderr)
        raise SystemExit(1)
