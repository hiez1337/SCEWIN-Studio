"""Generate composite GitHub showcase posters for SCEWIN Studio (RU & EN)."""

import os
from PIL import Image, ImageDraw, ImageFont, ImageFilter

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
SCREENSHOTS_DIR = os.path.join(REPO_ROOT, "docs", "screenshots")

WIDTH = 2400
HEIGHT = 1948
BG_COLOR = (11, 15, 23)  # #0B0F17 (Deep GitHub Dark Navy)

VARIANTS = {
    "ru": {
        "output": os.path.join(SCREENSHOTS_DIR, "showcase_github.png"),
        "eyebrow": "SCEWIN STUDIO  ·  AMI APTIO V UEFI",
        "title": "SCEWIN Studio · Версия 2.1",
        "subtitle": "WPF / .NET 8 · AMD AM4/AM5 & Intel · Уровни памяти & 1×/×N · 10 разделов BIOS",
        "chips": [
            "WPF & .NET 8",
            "AMI Aptio V NVRAM",
            "1× / ×N Синхронизация",
            "Dual Dump Diff",
            "Single-File EXE",
        ],
        "screens": [
            {
                "file": "01_dashboard.png",
                "title": "1. Панель управления и Diff-панель",
                "subtitle": "Статус Aptio V, HII CRC32, быстрые твики, 1×/×N и живой буфер изменений",
            },
            {
                "file": "03_memory_tuning.png",
                "title": "2. Память и тайминги (3 уровня)",
                "subtitle": "Разделение AMD CBS, MSI OC Overlay (0=Auto) и AMD PBS с фильтрами таймингов",
            },
            {
                "file": "02_overclocking.png",
                "title": "3. Разгон AMD, PBO и Curve Optimizer",
                "subtitle": "Лимиты PPT/TDC/EDC, скаляр PBO, оффсеты Curve Optimizer и синхронизация ×N",
            },
            {
                "file": "09_dual_dump_comparison.png",
                "title": "4. Сравнение двух дампов BIOS",
                "subtitle": "7-проходный матчер AM4/AM5, статистика различий и перенос «← Взять из Б»",
            },
        ],
    },
    "en": {
        "output": os.path.join(SCREENSHOTS_DIR, "showcase_github_en.png"),
        "eyebrow": "SCEWIN STUDIO  ·  AMI APTIO V UEFI",
        "title": "SCEWIN Studio · Version 2.1",
        "subtitle": "WPF / .NET 8 · AMD AM4/AM5 & Intel · Memory Tiers & 1×/×N · 10 BIOS Sections",
        "chips": [
            "WPF & .NET 8",
            "AMI Aptio V NVRAM",
            "1× / ×N Sync",
            "Dual Dump Diff",
            "Single-File EXE",
        ],
        "screens": [
            {
                "file": "01_dashboard.png",
                "title": "1. Dashboard & Live Diff Drawer",
                "subtitle": "Aptio V status, HII CRC32, quick tweaks, 1×/×N badges, and staged changes",
            },
            {
                "file": "03_memory_tuning.png",
                "title": "2. Memory & Timings (3 Tiers)",
                "subtitle": "AMD CBS, MSI OC Overlay (0=Auto), and AMD PBS disambiguation with chip filters",
            },
            {
                "file": "02_overclocking.png",
                "title": "3. AMD Overclocking, PBO & Curve",
                "subtitle": "PPT/TDC/EDC power limits, PBO scalar, Curve Optimizer, and ×N sync",
            },
            {
                "file": "09_dual_dump_comparison.png",
                "title": "4. Dual BIOS Dump Comparison",
                "subtitle": "7-pass AM4/AM5 matcher, diff statistics, CSV export, and 1-click transfer",
            },
        ],
    },
}


def get_font(name: str, size: int) -> ImageFont.FreeTypeFont:
    font_path = os.path.join(r"C:\Windows\Fonts", name)
    if os.path.exists(font_path):
        return ImageFont.truetype(font_path, size)
    return ImageFont.load_default()


def create_rounded_mask(size: tuple[int, int], radius: int) -> Image.Image:
    w, h = size
    # 2x supersampled mask for crisp anti-aliased corners
    mask = Image.new("L", (w * 2, h * 2), 0)
    draw = ImageDraw.Draw(mask)
    draw.rounded_rectangle([(0, 0), (w * 2 - 1, h * 2 - 1)], radius=radius * 2, fill=255)
    return mask.resize(size, Image.Resampling.LANCZOS)


def make_desktop_frame(screenshot_img: Image.Image, target_w: int, target_h: int) -> Image.Image:
    resized = screenshot_img.convert("RGBA").resize((target_w, target_h), Image.Resampling.LANCZOS)

    pad = 4
    frame_w = target_w + pad * 2
    frame_h = target_h + pad * 2
    inner_radius = 14
    outer_radius = inner_radius + pad

    mask = create_rounded_mask((target_w, target_h), inner_radius)

    frame = Image.new("RGBA", (frame_w, frame_h), (0, 0, 0, 0))
    draw = ImageDraw.Draw(frame)

    # Subtle dark window chassis with crisp hairline highlight
    draw.rounded_rectangle(
        [(0, 0), (frame_w - 1, frame_h - 1)],
        radius=outer_radius,
        fill=(24, 29, 39, 255),
        outline=(58, 70, 92, 255),
        width=2,
    )

    frame.paste(resized, (pad, pad), mask)
    return frame


def render_variant(cfg: dict) -> None:
    banner = Image.new("RGBA", (WIDTH, HEIGHT), (*BG_COLOR, 255))

    # Smooth ambient radial blue/cyan top glow (TeleClean signature style)
    glow = Image.new("RGBA", (WIDTH, HEIGHT), (0, 0, 0, 0))
    g_draw = ImageDraw.Draw(glow)
    g_draw.ellipse(
        [(WIDTH // 2 - 580, -340), (WIDTH // 2 + 580, 620)],
        fill=(29, 107, 255, 165),
    )
    g_draw.ellipse(
        [(WIDTH // 2 - 340, -180), (WIDTH // 2 + 340, 380)],
        fill=(70, 175, 255, 115),
    )
    glow = glow.filter(ImageFilter.GaussianBlur(135))
    banner = Image.alpha_composite(banner, glow)

    draw = ImageDraw.Draw(banner)

    font_eyebrow = get_font("segoeuib.ttf", 19)
    font_title = get_font("segoeuib.ttf", 66)
    font_sub = get_font("segoeui.ttf", 25)
    font_chip = get_font("segoeuib.ttf", 19)
    font_card_title = get_font("segoeuib.ttf", 28)
    font_card_sub = get_font("segoeui.ttf", 20)

    # Top eyebrow pill
    eyebrow_text = cfg["eyebrow"]
    eb = draw.textbbox((0, 0), eyebrow_text, font=font_eyebrow)
    eb_w = (eb[2] - eb[0]) + 46
    eb_h = 38
    eb_x = (WIDTH - eb_w) // 2
    eb_y = 54
    draw.rounded_rectangle(
        [(eb_x, eb_y), (eb_x + eb_w, eb_y + eb_h)],
        radius=19,
        fill=(14, 24, 42, 235),
        outline=(86, 164, 255, 190),
        width=1,
    )
    draw.text(
        (eb_x + (eb_w - (eb[2] - eb[0])) // 2, eb_y + 7),
        eyebrow_text,
        font=font_eyebrow,
        fill=(147, 197, 253, 255),
    )

    # Main title
    title_text = cfg["title"]
    tb = draw.textbbox((0, 0), title_text, font=font_title)
    title_x = (WIDTH - (tb[2] - tb[0])) // 2
    draw.text((title_x, 108), title_text, font=font_title, fill=(248, 250, 252, 255))

    # Subtitle
    sub_text = cfg["subtitle"]
    sb = draw.textbbox((0, 0), sub_text, font=font_sub)
    sub_x = (WIDTH - (sb[2] - sb[0])) // 2
    draw.text((sub_x, 198), sub_text, font=font_sub, fill=(203, 213, 225, 255))

    # Feature chips row
    chip_gap = 16
    chip_boxes = []
    total_chip_w = 0
    for text in cfg["chips"]:
        cb = draw.textbbox((0, 0), text, font=font_chip)
        w = (cb[2] - cb[0]) + 36
        chip_boxes.append((text, w, cb[2] - cb[0]))
        total_chip_w += w + chip_gap
    total_chip_w -= chip_gap

    curr_x = (WIDTH - total_chip_w) // 2
    chip_y = 250
    chip_h = 38
    for text, w, tw in chip_boxes:
        draw.rounded_rectangle(
            [(curr_x, chip_y), (curr_x + w, chip_y + chip_h)],
            radius=10,
            fill=(15, 23, 38, 225),
            outline=(56, 74, 104, 220),
            width=1,
        )
        draw.text(
            (curr_x + (w - tw) // 2, chip_y + 7),
            text,
            font=font_chip,
            fill=(226, 232, 240, 255),
        )
        curr_x += w + chip_gap

    # 2x2 Desktop Screenshots Grid
    card_w = 1080
    card_h = 675  # 16:10 matching 1440x900
    frame_w = card_w + 8
    frame_h = card_h + 8
    col_gap = 64
    left_margin = (WIDTH - (2 * frame_w + col_gap)) // 2
    row_ys = [342, 1126]

    for idx, item in enumerate(cfg["screens"]):
        col = idx % 2
        row = idx // 2
        pos_x = left_margin + col * (frame_w + col_gap)
        pos_y = row_ys[row]

        src_path = os.path.join(SCREENSHOTS_DIR, item["file"])
        if not os.path.exists(src_path):
            raise FileNotFoundError(f"Missing screenshot: {src_path}")

        with Image.open(src_path) as raw_img:
            framed = make_desktop_frame(raw_img, card_w, card_h)

        # Deep drop shadow
        shadow = Image.new("RGBA", (frame_w + 60, frame_h + 60), (0, 0, 0, 0))
        s_draw = ImageDraw.Draw(shadow)
        s_draw.rounded_rectangle(
            [(30, 34), (frame_w + 30, frame_h + 34)],
            radius=22,
            fill=(0, 0, 0, 175),
        )
        shadow = shadow.filter(ImageFilter.GaussianBlur(18))
        banner.alpha_composite(shadow, (pos_x - 30, pos_y - 24))
        banner.alpha_composite(framed, (pos_x, pos_y))

        # Re-create draw after alpha_composite
        draw = ImageDraw.Draw(banner)
        cap_y = pos_y + frame_h + 20
        draw.text((pos_x + 4, cap_y), item["title"], font=font_card_title, fill=(241, 245, 249, 255))
        draw.text((pos_x + 4, cap_y + 38), item["subtitle"], font=font_card_sub, fill=(148, 163, 184, 255))

    final_img = banner.convert("RGB")
    final_img.save(cfg["output"], "PNG", optimize=True)
    size_kb = os.path.getsize(cfg["output"]) / 1024
    print(f"Saved {cfg['output']} ({WIDTH}x{HEIGHT}, {size_kb:.1f} KB)")


def main() -> None:
    for lang, cfg in VARIANTS.items():
        print(f"Generating showcase ({lang})...")
        render_variant(cfg)


if __name__ == "__main__":
    main()
