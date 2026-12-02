"""Compare fixed 960×540 CodeWalker and Unity captures. Requires Pillow."""
import argparse
import json
from pathlib import Path

from PIL import Image, ImageChops, ImageStat

SCENES = ("Downtown", "SecondView", "Coast", "Countryside", "Night")
SIZE = (960, 540)
LIMITS = {"pixel_mae": 0.10, "coarse_mae": 0.065, "worst_region_mae": 0.14}


def mean_error(image):
    return sum(ImageStat.Stat(image).mean) / (3 * 255)


def compare(folder, scene):
    paths = [folder / f"CodeWalker-Unity-{backend}-{scene}.png"
             for backend in ("Legacy", "Native")]
    with Image.open(paths[0]) as reference_image, Image.open(paths[1]) as candidate_image:
        reference, candidate = reference_image.convert("RGB"), candidate_image.convert("RGB")
    if reference.size != SIZE or candidate.size != SIZE:
        raise ValueError(f"{scene} requires two {SIZE[0]} × {SIZE[1]} captures")
    difference = ImageChops.difference(reference, candidate)
    coarse = ImageChops.difference(
        reference.resize((120, 68), Image.Resampling.BOX),
        candidate.resize((120, 68), Image.Resampling.BOX))
    tile_width, tile_height = SIZE[0] // 8, SIZE[1] // 6
    regions = []
    for row in range(6):
        for column in range(8):
            x, y = column * tile_width, row * tile_height
            region = (x, y, x + tile_width, y + tile_height)
            regions.append((mean_error(difference.crop(region)), region))
    worst, region = max(regions)
    metrics = {"pixel_mae": mean_error(difference), "coarse_mae": mean_error(coarse),
               "worst_region_mae": worst}
    difference.point(lambda value: min(255, value * 3)).save(folder / f"Difference-{scene}.png")
    return {
        "passed": all(metrics[key] <= limit for key, limit in LIMITS.items()),
        "metrics": {key: round(value, 5) for key, value in metrics.items()},
        "worst_region_top_left": region[:2],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    args = parser.parse_args()
    scenes = {name: compare(args.folder, name) for name in SCENES}
    result = {"limits": LIMITS, "scenes": scenes}
    report = json.dumps(result, indent=2)
    (args.folder / "metrics.json").write_text(report + "\n", encoding="utf-8")
    print(report)
    return 0 if all(scene["passed"] for scene in scenes.values()) else 1


if __name__ == "__main__":
    raise SystemExit(main())
