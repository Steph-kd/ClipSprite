#!/usr/bin/env python3
"""Remove a baked light checkerboard using a border-seeded 4-connected fill.

This helper is for PNGs that already have the checkerboard painted into the
pixels (for example, a QA preview). It does not modify the input file.
"""

from __future__ import annotations

import argparse
import json
import os
import sys
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple

sys.dont_write_bytecode = True

ROOT = Path(__file__).resolve().parent.parent
GRAY = (222, 222, 222)
WHITE = (255, 255, 255)
POINTS = ((640, 760), (600, 820), (700, 700), (660, 900), (560, 780))


def is_inside(path: Path, root: Path = ROOT) -> bool:
    def normalized(value: Path) -> str:
        return os.path.normcase(os.path.abspath(str(value)))

    try:
        return os.path.commonpath([normalized(path), normalized(root)]) == normalized(root)
    except ValueError:
        return False


def parse_args(argv: Optional[List[str]] = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Remove a baked #DEDEDE/#FFFFFF checkerboard from a PNG."
    )
    parser.add_argument("--input", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--tolerance", type=int, default=6)
    parser.add_argument("--edge-chroma-max", type=int, default=10)
    parser.add_argument("--edge-dark", type=float, default=190.0)
    parser.add_argument("--edge-light", type=float, default=222.0)
    parser.add_argument("--edge-passes", type=int, default=3)
    parser.add_argument(
        "--decontaminate-edge-color",
        action=argparse.BooleanOptionalAction,
        default=True,
        help="Replace checker-contaminated RGB on partial edge pixels with the nearest opaque color.",
    )
    parser.add_argument("--overwrite", action="store_true")
    return parser.parse_args(argv)


def main(argv: Optional[List[str]] = None) -> int:
    args = parse_args(argv)
    input_path = args.input.resolve()
    output_path = args.output.resolve()

    if not is_inside(input_path) or not is_inside(output_path):
        raise SystemExit("输入和输出都必须位于 E:\\ClipSprite\\picture 内。")
    if not input_path.is_file():
        raise SystemExit(f"输入文件不存在：{input_path}")
    if input_path == output_path:
        raise SystemExit("输出路径不能等于输入路径。")
    if output_path.exists() and not args.overwrite:
        raise SystemExit(f"输出已存在，加 --overwrite 才会替换：{output_path}")

    try:
        import numpy as np
        from PIL import Image
        from scipy import ndimage
    except ImportError as exc:
        raise SystemExit("需要 Pillow、numpy 与 scipy，请先安装相关依赖或切换到已配置的环境运行。") from exc

    with Image.open(input_path) as opened:
        input_mode = opened.mode
        input_size = opened.size
        input_info = dict(opened.info)
        rgb = np.asarray(opened.convert("RGB"), dtype=np.uint8)

    if rgb.ndim != 3 or rgb.shape[2] != 3:
        raise SystemExit("输入不是 RGB 位图。")

    height, width = rgb.shape[:2]
    rgb_i16 = rgb.astype(np.int16)
    cross = np.array([[0, 1, 0], [1, 1, 1], [0, 1, 0]], dtype=np.uint8)

    def near(color: Tuple[int, int, int]) -> Any:
        return (
            (np.abs(rgb_i16[..., 0] - color[0]) <= args.tolerance)
            & (np.abs(rgb_i16[..., 1] - color[1]) <= args.tolerance)
            & (np.abs(rgb_i16[..., 2] - color[2]) <= args.tolerance)
        )

    candidate = near(GRAY) | near(WHITE)
    labels, _ = ndimage.label(candidate, structure=cross)
    border_labels = np.unique(
        np.concatenate((labels[0, :], labels[-1, :], labels[:, 0], labels[:, -1]))
    )
    border_labels = border_labels[border_labels != 0]
    background = np.isin(labels, border_labels)

    alpha = np.full((height, width), 255, dtype=np.uint8)
    alpha[background] = 0

    luminance = (
        0.299 * rgb_i16[..., 0]
        + 0.587 * rgb_i16[..., 1]
        + 0.114 * rgb_i16[..., 2]
    )
    chroma = rgb_i16.max(axis=2) - rgb_i16.min(axis=2)
    edge_alpha = np.clip(
        (args.edge_light - luminance)
        / max(1e-9, args.edge_light - args.edge_dark)
        * 255.0,
        0.0,
        255.0,
    ).astype(np.uint8)

    transparent = background.copy()
    edge_adjusted = 0
    for _ in range(max(0, args.edge_passes)):
        ring = ndimage.binary_dilation(transparent, structure=cross) & ~transparent
        eligible = (
            ring
            & (chroma <= args.edge_chroma_max)
            & (luminance > args.edge_dark)
        )
        if not np.any(eligible):
            break
        alpha[eligible] = edge_alpha[eligible]
        edge_adjusted += int(eligible.sum())
        # Continue only through pixels that are already effectively background.
        new_zero = eligible & (edge_alpha <= 32)
        if not np.any(new_zero):
            break
        transparent = transparent | new_zero

    rgba = np.dstack((rgb, alpha)).astype(np.uint8)
    rgba[alpha == 0, :3] = 255
    edge_color_decontaminated = 0
    if args.decontaminate_edge_color:
        opaque = (~background) & (alpha == 255)
        if np.any(opaque):
            nearest = ndimage.distance_transform_edt(
                ~opaque, return_distances=False, return_indices=True
            )
            nearest_rgb = rgb[nearest[0], nearest[1]]
            edge = (alpha > 0) & (alpha < 255)
            rgba[edge, :3] = nearest_rgb[edge]
            edge_color_decontaminated = int(edge.sum())

    save_kwargs: Dict[str, Any] = {"format": "PNG"}
    if "icc_profile" in input_info:
        save_kwargs["icc_profile"] = input_info["icc_profile"]
    output_image = Image.fromarray(rgba)
    output_image.save(output_path, **save_kwargs)

    with Image.open(output_path) as written:
        output_mode = written.mode
        output_size = written.size
        output_rgba = np.asarray(written.convert("RGBA"), dtype=np.uint8)

    out_alpha = output_rgba[..., 3]
    corners = [
        int(out_alpha[0, 0]),
        int(out_alpha[0, -1]),
        int(out_alpha[-1, 0]),
        int(out_alpha[-1, -1]),
    ]
    transparent_pixels = int((out_alpha == 0).sum())
    transparent_fraction = transparent_pixels / float(height * width)
    points = [
        {
            "x": x,
            "y": y,
            "rgba": [int(v) for v in output_rgba[y, x]],
        }
        for x, y in POINTS
    ]
    near_gray = (
        (np.abs(output_rgba[..., 0].astype(np.int16) - GRAY[0]) <= 4)
        & (np.abs(output_rgba[..., 1].astype(np.int16) - GRAY[1]) <= 4)
        & (np.abs(output_rgba[..., 2].astype(np.int16) - GRAY[2]) <= 4)
    )
    near_white = (
        (np.abs(output_rgba[..., 0].astype(np.int16) - WHITE[0]) <= 4)
        & (np.abs(output_rgba[..., 1].astype(np.int16) - WHITE[1]) <= 4)
        & (np.abs(output_rgba[..., 2].astype(np.int16) - WHITE[2]) <= 4)
    )
    near_checker_opaque = int(((near_gray | near_white) & (out_alpha > 0)).sum())
    near_checker_opaque_fraction = near_checker_opaque / float(height * width)

    checks = {
        "corners_alpha_zero": all(value == 0 for value in corners),
        "transparent_fraction_60_85": 0.60 <= transparent_fraction <= 0.85,
        "body_points_alpha_255": all(point["rgba"][3] == 255 for point in points),
        "near_checker_opaque_under_1pct": near_checker_opaque_fraction < 0.01,
        "output_is_rgba": output_mode == "RGBA",
    }

    report = {
        "input": {
            "path": str(input_path),
            "bytes": input_path.stat().st_size,
            "width": input_size[0],
            "height": input_size[1],
            "mode": input_mode,
        },
        "output": {
            "path": str(output_path),
            "bytes": output_path.stat().st_size,
            "width": output_size[0],
            "height": output_size[1],
            "mode": output_mode,
        },
        "tolerance_per_channel": args.tolerance,
        "background_candidate_fraction": float(candidate.mean()),
        "filled_pixels": transparent_pixels,
        "transparent_fraction": transparent_fraction,
        "edge_alpha_adjusted_pixels": edge_adjusted,
        "edge_color_decontaminated_pixels": edge_color_decontaminated,
        "edge_alpha_mapping": {
            "chroma_max": args.edge_chroma_max,
            "dark_luminance": args.edge_dark,
            "light_luminance": args.edge_light,
            "passes": args.edge_passes,
            "decontaminate_edge_color": args.decontaminate_edge_color,
        },
        "corners_alpha": corners,
        "body_points": points,
        "near_checker_opaque_pixels": near_checker_opaque,
        "near_checker_opaque_fraction": near_checker_opaque_fraction,
        "checks": checks,
    }
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0 if all(checks.values()) else 2


if __name__ == "__main__":
    raise SystemExit(main())
