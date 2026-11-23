#!/usr/bin/env python3
"""从 Modules/ 生成本地测试版模块（带后缀，避免和在线版冲突）。

为什么需要
----------
Omni 用模块的类型名（InternalName）区分模块。本地版若与在线版同名，两者在宿主眼里
就是同一个模块：抢同一份配置、同一个启用状态，装上直接冲突。所以类名必须改。

  · 类名          LKami9TitleHelper  ->  LKami9TitleHelperLocal
  · 标题词条      LKami9称号助手      ->  LKami9称号助手（本地）

类名一改，`OmniCommandCatalog.FormatModule(nameof(...))` 生成的宿主路由会跟着变，
配置也会落到独立的一份，所以本地版可以放心玩、不会污染线上配置。

短命令默认**不改**：命令只是运行时注册的入口，和模块身份无关。保持一致才能测到真命令。
代价是两个版本不能同时启用——都启用会抢 `AddHandler` 注册，谁抢到不确定。
真要同时启用，加 `--rename-commands`。

用法
----
  python tools/make_local.py --all                       # 全部模块
  python tools/make_local.py LKami9TitleHelper           # 单个
  python tools/make_local.py LKami9TitleHelper --suffix L
  python tools/make_local.py --all --deploy "D:/Omni/本地模块"

输出默认写到 local/（已在 .gitignore 里，不会进仓库）。
"""

from __future__ import annotations

import argparse
import json
import pathlib
import re
import shutil
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
MANIFEST = ROOT / "TreeHouseModules.json"
DEFAULT_OUT = ROOT / "local"
DEFAULT_SUFFIX = "Local"
LOCAL_MARK = "（本地）"

# 短命令令牌本身（L9CHH 这类）。不带斜杠匹配，才能同时覆盖
# "/L9HD"、"[L9HD] 用法：/L9HD GO" 这些带方括号的说明文本。
SHORT_CMD = re.compile(r"\bL9[A-Za-z0-9]+")
TITLE = re.compile(r'(\["Title"\]\s*=\s*")((?:[^"\\]|\\.)*)(")')


def die(msg: str) -> None:
    print(f"错误：{msg}")
    sys.exit(1)


def load_modules() -> list[tuple[str, str]]:
    if not MANIFEST.is_file():
        die(f"找不到清单 {MANIFEST}")
    data = json.loads(MANIFEST.read_text(encoding="utf-8"))
    out: list[tuple[str, str]] = []
    for item in data.get("Modules", []):
        name, rel = item.get("InternalName"), item.get("File")
        if name and rel:
            out.append((name, rel))
    if not out:
        die("清单里没有模块")
    return out


def transform(text: str, name: str, suffix: str, rename_commands: bool) -> tuple[str, str, list[str]]:
    """返回 (新文本, 新类名, 改动说明列表)。"""
    new_name = name + suffix
    notes: list[str] = []

    # 1. 短命令：默认不改，本地版和线上版命令保持一致，测的就是真命令。
    #    只有需要两个版本同时启用时（--rename-commands）才加后缀，否则会抢注册。
    cmds = sorted({m.group(0) for m in SHORT_CMD.finditer(text)})
    if rename_commands:
        for cmd in cmds:
            text = re.sub(rf"\b{re.escape(cmd)}(?![A-Za-z0-9])", cmd + suffix, text)
        if cmds:
            notes.append("短命令 " + " / ".join(f"/{c} -> /{c}{suffix}" for c in cmds))
    elif cmds:
        notes.append("短命令保持不变 " + " / ".join(f"/{c}" for c in cmds) + "（测试时须停用线上版）")

    # 2. 标题词条加「（本地）」
    def add_mark(m: re.Match[str]) -> str:
        title = m.group(2)
        if LOCAL_MARK in title:
            return m.group(0)
        return f"{m.group(1)}{title}{LOCAL_MARK}{m.group(3)}"

    text, count = TITLE.subn(add_mark, text, count=1)
    if count:
        notes.append(f"标题追加「{LOCAL_MARK}」")

    # 3. 类名整体改名（含 nameof、日志前缀、注释）
    #    放最后，避免前面的替换把类名里的片段当命令处理
    text, n = re.subn(rf"\b{re.escape(name)}\b", new_name, text)
    if not n:
        die(f"{name}: 文件里找不到这个标识符，改名失败")
    notes.append(f"类名 {name} -> {new_name}（{n} 处）")

    return text, new_name, notes


def check(text: str, new_name: str, old_name: str, origin: str) -> None:
    """生成后自检，对齐 Omni 的加载前提。"""
    problems: list[str] = []
    if "[ModuleApiVersion(1)]" not in text:
        problems.append("缺少 [ModuleApiVersion(1)]")
    if not re.search(r":\s*OmniModuleBase\b", text):
        problems.append("没有继承 OmniModuleBase")
    if not re.search(rf"class\s+{re.escape(new_name)}\b", text):
        problems.append(f"找不到类声明 class {new_name}")
    if re.search(rf"class\s+{re.escape(old_name)}\b", text):
        problems.append("旧类名仍残留")
    if problems:
        die(f"{origin} 生成结果异常：" + "；".join(problems))


def main() -> int:
    ap = argparse.ArgumentParser(add_help=True)
    ap.add_argument("modules", nargs="*", help="要生成的 InternalName；留空配合 --all")
    ap.add_argument("--all", action="store_true", help="生成清单里的全部模块")
    ap.add_argument("--suffix", default=DEFAULT_SUFFIX, help=f"后缀，默认 {DEFAULT_SUFFIX}")
    ap.add_argument("--out", default=str(DEFAULT_OUT), help="输出目录，默认 local/")
    ap.add_argument("--deploy", default="", help="生成后额外复制到这个目录（Omni 的本地模块目录）")
    ap.add_argument("--rename-commands", action="store_true",
                    help="给短命令也加后缀。只在需要本地版与线上版同时启用时才用；"
                         "否则会抢 AddHandler 注册，谁抢到不确定")
    args = ap.parse_args()

    if not re.fullmatch(r"[A-Za-z][A-Za-z0-9]*", args.suffix):
        die("后缀必须是字母开头的字母数字串，且不能为空")

    catalog = load_modules()
    known = {name for name, _ in catalog}
    if args.all:
        targets = catalog
    elif args.modules:
        unknown = [m for m in args.modules if m not in known]
        if unknown:
            die("清单里没有这些模块：" + "、".join(unknown))
        targets = [(n, f) for n, f in catalog if n in set(args.modules)]
    else:
        die("请给出模块名，或加 --all")

    out_dir = pathlib.Path(args.out)
    out_dir.mkdir(parents=True, exist_ok=True)

    print(f"后缀 = {args.suffix}，输出 = {out_dir}")
    print()
    written: list[pathlib.Path] = []
    for name, rel in targets:
        src = ROOT / rel
        if not src.is_file():
            die(f"源文件不存在 {rel}")
        text = src.read_text(encoding="utf-8")
        new_text, new_name, notes = transform(text, name, args.suffix, args.rename_commands)
        check(new_text, new_name, name, name)
        dst = out_dir / f"{new_name}.cs"
        dst.write_text(new_text, encoding="utf-8", newline="\n")
        written.append(dst)
        print(f"  ✓ {new_name}.cs")
        for note in notes:
            print(f"      {note}")

    if args.deploy:
        deploy = pathlib.Path(args.deploy)
        if not deploy.is_dir():
            print()
            print(f"提醒：部署目录不存在，已跳过复制 —— {deploy}")
        else:
            for path in written:
                shutil.copy2(path, deploy / path.name)
            print()
            print(f"已复制 {len(written)} 个文件到 {deploy}")

    print()
    print(f"共生成 {len(written)} 个本地版。宿主要求每个文件独立编译，逐个装上测就行。")
    if not args.rename_commands:
        print("提醒：短命令与线上版一致，测试期间请先停用线上版，否则两边会抢同一个命令注册，")
        print("      谁抢到不确定，你可能测到的是线上版的行为。")
    print("测完确认没问题，再让我把改动同步回 Modules/ 并推送在线版。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
