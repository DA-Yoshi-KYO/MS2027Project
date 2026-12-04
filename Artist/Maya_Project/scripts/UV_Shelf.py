# -*- coding: utf-8 -*-
"""
UV Quick Dock (horizontal shelf, icon + overlay label)
- 横一列のシェルフ型 / アイコン + ラベル重ね表示
- 「＋」: UVエディタのメニューから追加 / 空ボタン追加
- 「⚙」: 書き出し / 読み込み / 表示設定(アイコンサイズ・間隔)
- Script Editorから中ボタンドラッグ&ドロップでも登録(ドロップ位置に挿入)
- 右クリック: 編集 / アイコン変更 / 削除
- 実行したコマンドはGキー(Repeat Last)で繰り返し可能
"""
import base64
import json
import os
import re
import shutil
import maya.cmds as cmds
import maya.mel as mel
import maya.OpenMayaUI as omui

try:
    from PySide6 import QtWidgets, QtCore, QtGui
    from shiboken6 import wrapInstance
except ImportError:
    from PySide2 import QtWidgets, QtCore, QtGui
    from shiboken2 import wrapInstance

WS_NAME = "uvQuickDockWorkspaceControl"
PREF_DIR = cmds.internalVar(userPrefDir=True)
USER_JSON = os.path.join(PREF_DIR, "uv_quick_dock_actions.json")
SETTINGS_JSON = os.path.join(PREF_DIR, "uv_quick_dock_settings.json")
ICON_DIR = os.path.join(PREF_DIR, "icons", "uv_quick_dock")
PICKER_MAX = 600

EXPORT_FORMAT = "uv_quick_dock"
EXPORT_VERSION = 1
ICON_EXTS = (".png", ".jpg", ".jpeg", ".svg", ".ico")
ICON_FILE_MAX = 2 * 1024 * 1024  # 取り込むアイコン1枚あたりの上限

# ----------------------------------------------------------------------
# 表示設定
# ----------------------------------------------------------------------
ICON_MIN, ICON_MAX = 16, 64
SPACING_MIN, SPACING_MAX = 0, 24
DEFAULT_SETTINGS = {"icon_size": 28, "spacing": 4}
SETTINGS = dict(DEFAULT_SETTINGS)


def _clamp(v, lo, hi, default):
    try:
        return max(lo, min(hi, int(v)))
    except (TypeError, ValueError):
        return default


def sanitize_settings(d):
    d = d if isinstance(d, dict) else {}
    return {"icon_size": _clamp(d.get("icon_size"), ICON_MIN, ICON_MAX,
                                DEFAULT_SETTINGS["icon_size"]),
            "spacing": _clamp(d.get("spacing"), SPACING_MIN, SPACING_MAX,
                              DEFAULT_SETTINGS["spacing"])}


def load_settings():
    try:
        with open(SETTINGS_JSON, "r", encoding="utf-8") as f:
            SETTINGS.update(sanitize_settings(json.load(f)))
    except Exception:
        pass


def save_settings():
    with open(SETTINGS_JSON, "w", encoding="utf-8") as f:
        json.dump(SETTINGS, f, ensure_ascii=False, indent=2)


def icon_size():
    return SETTINGS["icon_size"]


def spacing():
    return SETTINGS["spacing"]


def btn_h():
    return icon_size() + 12


def btn_w():
    return max(46, icon_size() + 18)


def label_px():
    return max(8, min(12, icon_size() // 3))


def _exec(obj):
    return obj.exec() if hasattr(obj, "exec") else obj.exec_()


# ----------------------------------------------------------------------
# アイコン / ラベル
# ----------------------------------------------------------------------
def resolve_icon(spec):
    """':/xxx.png'(Maya内蔵) / フルパス / ICON_DIR内ファイル名。存在しなければ空"""
    if not spec:
        return QtGui.QIcon()
    if spec.startswith(":"):
        return QtGui.QIcon(spec) if QtCore.QFile.exists(spec) else QtGui.QIcon()
    if os.path.isfile(spec):
        return QtGui.QIcon(spec)
    p = os.path.join(ICON_DIR, spec)
    return QtGui.QIcon(p) if os.path.isfile(p) else QtGui.QIcon()


def make_text_icon(label, text=True):
    """アイコン未指定時の代替タイル。ラベルを重ねる場合は文字なし(text=False)"""
    sz = icon_size()
    pm = QtGui.QPixmap(sz, sz)
    pm.fill(QtGui.QColor(80, 90, 105))
    if text:
        p = QtGui.QPainter(pm)
        p.setPen(QtGui.QColor(235, 235, 235))
        f = p.font()
        f.setBold(True)
        f.setPixelSize(int(sz * 0.45))
        p.setFont(f)
        p.drawText(pm.rect(), QtCore.Qt.AlignCenter, (label or "?")[:2])
        p.end()
    return QtGui.QIcon(pm)


def _auto_short(label):
    """ラベル表示の初期値。'Isolate Select: Add Selected' -> 'Add Selected'"""
    return (label or "").split(":")[-1].strip()


class ShelfButton(QtWidgets.QToolButton):
    """アイコンの下部にラベルを重ねて描くボタン(Mayaシェルフの overlay label 風)"""

    def __init__(self, short="", parent=None):
        super(ShelfButton, self).__init__(parent)
        self._short = short

    def paintEvent(self, e):
        super(ShelfButton, self).paintEvent(e)
        if not self._short:
            return
        p = QtGui.QPainter(self)
        f = p.font()
        f.setPixelSize(label_px())
        f.setBold(True)
        p.setFont(f)
        fm = QtGui.QFontMetrics(f)
        text = fm.elidedText(self._short, QtCore.Qt.ElideRight, self.width() - 4)
        x = (self.width() - fm.horizontalAdvance(text)) // 2
        y = self.height() - fm.descent() - 3
        p.setPen(QtGui.QColor(0, 0, 0, 230))
        for dx, dy in ((1, 1), (-1, 1), (1, -1), (-1, -1), (0, 1), (1, 0)):
            p.drawText(QtCore.QPoint(x + dx, y + dy), text)
        p.setPen(QtGui.QColor(255, 255, 255))
        p.drawText(QtCore.QPoint(x, y), text)
        p.end()


class IconPicker(QtWidgets.QDialog):
    """Maya内蔵リソースを検索して選ぶ"""
    _cache = None

    def __init__(self, parent=None):
        super(IconPicker, self).__init__(parent)
        self.setWindowTitle("アイコン選択 (Maya内蔵)")
        self.resize(520, 480)

        lay = QtWidgets.QVBoxLayout(self)
        self.filter = QtWidgets.QLineEdit()
        self.filter.setPlaceholderText("検索 (例: uv, cut, sew, unfold)")
        self.filter.textChanged.connect(self.populate)
        self.info = QtWidgets.QLabel()
        self.list = QtWidgets.QListWidget()
        self.list.setViewMode(QtWidgets.QListView.IconMode)
        self.list.setMovement(QtWidgets.QListView.Static)
        self.list.setResizeMode(QtWidgets.QListView.Adjust)
        self.list.setIconSize(QtCore.QSize(32, 32))
        self.list.setGridSize(QtCore.QSize(44, 44))
        self.list.itemDoubleClicked.connect(lambda *_: self.accept())
        lay.addWidget(self.filter)
        lay.addWidget(self.list)
        lay.addWidget(self.info)
        bb = QtWidgets.QDialogButtonBox(
            QtWidgets.QDialogButtonBox.Ok | QtWidgets.QDialogButtonBox.Cancel)
        bb.accepted.connect(self.accept)
        bb.rejected.connect(self.reject)
        lay.addWidget(bb)

        if IconPicker._cache is None:
            names = cmds.resourceManager(nameFilter="*") or []
            valid = []
            for n in names:
                spec = n if n.startswith(":") else ":/" + n
                if QtCore.QFile.exists(spec):
                    valid.append(spec)
            IconPicker._cache = sorted(valid)
        self.populate()

    def populate(self, *_):
        key = self.filter.text().strip().lower()
        self.list.clear()
        hits = [s for s in IconPicker._cache if key in s.lower()]
        for spec in hits[:PICKER_MAX]:
            it = QtWidgets.QListWidgetItem(QtGui.QIcon(spec), "")
            it.setToolTip(spec)
            it.setData(QtCore.Qt.UserRole, spec)
            self.list.addItem(it)
        self.info.setText("{} 件ヒット (表示 {} 件) / 全 {} 件".format(
            len(hits), min(len(hits), PICKER_MAX), len(IconPicker._cache)))

    def selected(self):
        it = self.list.currentItem()
        return it.data(QtCore.Qt.UserRole) if it else ""


# ----------------------------------------------------------------------
# コード登録用デコレータ(任意)
# ----------------------------------------------------------------------
ACTIONS = []


def action(label, tip="", icon="", short=None):
    def deco(func):
        ACTIONS.append({"label": label, "tip": tip, "icon": icon,
                        "short": _auto_short(label) if short is None else short,
                        "func": func, "custom": False})
        return func
    return deco


# ---- 組み込みボタンを足したい場合はここに @action で追加 ----------------
# (@action で登録したボタンは、書き出し・Gキー繰り返しの対象外)


# ----------------------------------------------------------------------
# JSON保存 / 実行
# ----------------------------------------------------------------------
def _run_code(lang, code):
    if lang == "MEL":
        mel.eval(code)
    else:
        exec(code, {"cmds": cmds, "mel": mel, "__name__": "__uv_custom__"})


def _to_repeat_string(lang, code):
    """repeatLast に渡すMEL文字列を作る。Pythonは python("...") で包む"""
    if lang == "MEL":
        return code
    body = "from maya import cmds, mel\n" + code
    esc = (body.replace("\\", "\\\\").replace('"', '\\"')
               .replace("\r", "").replace("\n", "\\n"))
    return 'python("{}")'.format(esc)


def _load_custom():
    if not os.path.exists(USER_JSON):
        return []
    try:
        with open(USER_JSON, "r", encoding="utf-8") as f:
            return json.load(f)
    except Exception as e:
        cmds.warning("カスタムアクションの読み込みに失敗: {}".format(e))
        return []


def _save_custom(items):
    with open(USER_JSON, "w", encoding="utf-8") as f:
        json.dump(items, f, ensure_ascii=False, indent=2)


def _guess_lang(code):
    """名前だけ('polyMapCut;'等)はMEL、Pythonとして構文が通ればPython、通らなければMEL"""
    if re.fullmatch(r"\s*[A-Za-z_]\w*\s*;?\s*", code):
        return "MEL"
    try:
        compile(code, "<drop>", "exec")
        return "Python"
    except SyntaxError:
        return "MEL"


def _default_label(code):
    for line in code.strip().splitlines():
        line = line.strip()
        if line and not line.startswith(("#", "//")):
            return line[:16]
    return "?"


# ----------------------------------------------------------------------
# 書き出し / 読み込み
# ----------------------------------------------------------------------
def _icon_file(spec):
    """アイコン指定が実ファイルならそのパスを返す(内蔵 ':/' は空)"""
    if not spec or spec.startswith(":"):
        return ""
    if os.path.isfile(spec):
        return spec
    p = os.path.join(ICON_DIR, spec)
    return p if os.path.isfile(p) else ""


def build_export(items):
    """登録ボタン+表示設定を、他PCへ渡せる辞書にする。
    画像ファイルのアイコンはbase64で埋め込み、内蔵(':/')は名前のまま"""
    buttons = []
    for d in items:
        e = dict(d)
        f = _icon_file(d.get("icon", ""))
        if f:
            try:
                with open(f, "rb") as fp:
                    data = fp.read()
                name = os.path.basename(f)
                e["icon"] = name
                e["icon_data"] = {"name": name,
                                  "b64": base64.b64encode(data).decode("ascii")}
            except Exception as ex:
                cmds.warning("アイコンの埋め込みに失敗: {} ({})".format(f, ex))
        buttons.append(e)
    return {"format": EXPORT_FORMAT, "version": EXPORT_VERSION,
            "settings": dict(SETTINGS), "buttons": buttons}


def parse_import(path):
    """ファイルを検証して (buttons, settings or None) を返す。コードは実行しない"""
    with open(path, "r", encoding="utf-8") as f:
        data = json.load(f)
    if not isinstance(data, dict) or data.get("format") != EXPORT_FORMAT:
        raise ValueError("UV Quick Dock の書き出しファイルではありません")
    raw = data.get("buttons")
    if not isinstance(raw, list):
        raise ValueError("buttons がありません")
    buttons = []
    for b in raw:
        if not isinstance(b, dict) or not isinstance(b.get("code"), str) \
                or not b["code"].strip():
            continue
        lang = b.get("lang") if b.get("lang") in ("Python", "MEL") \
            else _guess_lang(b["code"])
        label = b.get("label") if isinstance(b.get("label"), str) and b["label"] \
            else _default_label(b["code"])
        item = {"label": label, "icon": str(b.get("icon", "") or ""),
                "lang": lang, "code": b["code"]}
        if isinstance(b.get("short"), str):
            item["short"] = b["short"]
        if isinstance(b.get("icon_data"), dict):
            item["icon_data"] = b["icon_data"]
        buttons.append(item)
    settings = sanitize_settings(data["settings"]) \
        if isinstance(data.get("settings"), dict) else None
    return buttons, settings


def _store_icon(name, b64):
    """埋め込みアイコンをICON_DIRへ保存し、保存したファイル名を返す(失敗時は空)"""
    try:
        name = str(name).replace("\\", "/").split("/")[-1]
        name = re.sub(r"[^\w.\-]", "_", name)
        stem, ext = os.path.splitext(name)
        if ext.lower() not in ICON_EXTS or not stem:
            return ""
        data = base64.b64decode(b64)
        if not data or len(data) > ICON_FILE_MAX:
            return ""
        if not os.path.isdir(ICON_DIR):
            os.makedirs(ICON_DIR)
        cand, n = name, 1
        while os.path.exists(os.path.join(ICON_DIR, cand)):
            with open(os.path.join(ICON_DIR, cand), "rb") as fp:
                if fp.read() == data:     # 同一内容なら再利用
                    return cand
            cand = "{}_{}{}".format(stem, n, ext)
            n += 1
        with open(os.path.join(ICON_DIR, cand), "wb") as fp:
            fp.write(data)
        return cand
    except Exception:
        return ""


def materialize_icons(buttons):
    """埋め込みアイコンを保存し、iconをICON_DIR内のファイル名に差し替える"""
    out = []
    for b in buttons:
        b = dict(b)
        data = b.pop("icon_data", None)
        if data:
            saved = _store_icon(data.get("name", ""), data.get("b64", ""))
            if saved:
                b["icon"] = saved
        out.append(b)
    return out


# ----------------------------------------------------------------------
# UVエディタのメニュー読み取り
# ----------------------------------------------------------------------
def _q(item, flag, default=""):
    try:
        v = cmds.menuItem(item, q=True, **{flag: True})
        return default if v is None else v
    except Exception:
        return default


def _menu_items(menu):
    try:
        return cmds.menu(menu, q=True, itemArray=True) or []
    except Exception:
        return []


def _read_menu(menu, path, sub_names):
    out = []
    for it in _menu_items(menu):
        if _q(it, "divider", False):
            continue
        label = _q(it, "label", "")
        if _q(it, "subMenu", False):
            sub_names.add(it)
            out.append({"label": label or it, "children":
                        _read_menu(it, path + [label], sub_names)})
            continue
        cmd = _q(it, "command", "")
        if not isinstance(cmd, str):
            cmd = ""
        src = str(_q(it, "sourceType", "mel")).lower()
        lang = "Python" if src.startswith("py") else "MEL"
        parent = path[-1] if path else ""
        if not label:  # オプションボックス等
            label = (parent + " [Option]") if parent else it
        full = "{}: {}".format(parent, label) if parent else label
        out.append({"label": label, "full_label": full, "command": cmd.strip(),
                    "lang": lang, "item": it})
    return out


def collect_uv_menu_tree():
    panels = cmds.getPanel(scriptType="polyTexturePlacementPanel") or []
    if not panels:
        return []
    cands = [m for m in (cmds.lsUI(menus=True) or [])
             if any(p in m for p in panels)]
    sub_names = set()
    tree = {}
    for m in cands:
        try:
            label = cmds.menu(m, q=True, label=True) or m
        except Exception:
            label = m
        tree[m] = (label, _read_menu(m, [], sub_names))
    return [tree[m] for m in cands if m not in sub_names and tree[m][1]]


class MenuImportDialog(QtWidgets.QDialog):
    def __init__(self, parent=None):
        super(MenuImportDialog, self).__init__(parent)
        self.setWindowTitle("UVエディタのメニューから追加")
        self.resize(640, 520)
        lay = QtWidgets.QVBoxLayout(self)

        self.filter = QtWidgets.QLineEdit()
        self.filter.setPlaceholderText("検索 (項目名・コマンド)")
        self.filter.textChanged.connect(self._apply_filter)
        lay.addWidget(self.filter)

        self.tree = QtWidgets.QTreeWidget()
        self.tree.setColumnCount(2)
        self.tree.setHeaderLabels(["項目", "コマンド"])
        self.tree.setSelectionMode(QtWidgets.QAbstractItemView.ExtendedSelection)
        self.tree.setColumnWidth(0, 260)
        self.tree.itemDoubleClicked.connect(self._dbl)
        lay.addWidget(self.tree)

        self.info = QtWidgets.QLabel(
            "複数選択して追加できます。コマンドが空の項目(灰色)は追加できません。")
        self.info.setWordWrap(True)
        lay.addWidget(self.info)

        bb = QtWidgets.QDialogButtonBox(
            QtWidgets.QDialogButtonBox.Ok | QtWidgets.QDialogButtonBox.Cancel)
        bb.accepted.connect(self.accept)
        bb.rejected.connect(self.reject)
        lay.addWidget(bb)

        roots = collect_uv_menu_tree()
        if not roots:
            self.info.setText("UVエディタのメニューが見つかりません。"
                              "UVエディタを開いてから再度実行してください。")
        for label, nodes in roots:
            top = QtWidgets.QTreeWidgetItem([label, ""])
            self.tree.addTopLevelItem(top)
            self._add_nodes(top, nodes)
        self.tree.expandToDepth(0)

    def _add_nodes(self, parent, nodes):
        for n in nodes:
            if "children" in n:
                it = QtWidgets.QTreeWidgetItem([n["label"], ""])
                parent.addChild(it)
                self._add_nodes(it, n["children"])
            else:
                it = QtWidgets.QTreeWidgetItem(
                    [n["label"], n["command"].replace("\n", " ")])
                parent.addChild(it)
                if n["command"]:
                    it.setData(0, QtCore.Qt.UserRole, n)
                else:
                    it.setDisabled(True)

    def _apply_filter(self, text):
        key = text.strip().lower()

        def visit(it):
            if it.childCount() == 0:
                vis = (not key) or key in it.text(0).lower() \
                    or key in it.text(1).lower()
            else:
                vis = False
                for i in range(it.childCount()):
                    if visit(it.child(i)):
                        vis = True
                if key and vis:
                    it.setExpanded(True)
            it.setHidden(not vis)
            return vis

        for i in range(self.tree.topLevelItemCount()):
            visit(self.tree.topLevelItem(i))

    def _dbl(self, item, _col):
        if item.data(0, QtCore.Qt.UserRole):
            self.accept()

    def results(self):
        out = []
        for it in self.tree.selectedItems():
            n = it.data(0, QtCore.Qt.UserRole)
            if n:
                out.append({"label": n["full_label"], "short": n["label"],
                            "icon": "", "lang": n["lang"], "code": n["command"]})
        return out


# ----------------------------------------------------------------------
# 編集 / 設定ダイアログ
# ----------------------------------------------------------------------
class EditDialog(QtWidgets.QDialog):
    def __init__(self, data, parent=None):
        super(EditDialog, self).__init__(parent)
        self.setWindowTitle("ボタン編集")
        self.resize(460, 400)
        lay = QtWidgets.QFormLayout(self)

        self.label = QtWidgets.QLineEdit(data.get("label", ""))
        self.short = QtWidgets.QLineEdit(
            data["short"] if "short" in data else _auto_short(data.get("label", "")))
        self.short.setPlaceholderText("ボタン上に表示する短い名前 (空欄で非表示)")
        self.lang = QtWidgets.QComboBox()
        self.lang.addItems(["Python", "MEL"])
        self.lang.setCurrentText(data.get("lang", "Python"))

        self.icon = QtWidgets.QLineEdit(data.get("icon", ""))
        self.icon.setPlaceholderText(":/xxx.png / ファイルパス / icons内のファイル名")
        pick = QtWidgets.QPushButton("内蔵から選択")
        pick.clicked.connect(self._pick)
        browse = QtWidgets.QPushButton("ファイル")
        browse.clicked.connect(self._browse)
        self.preview = QtWidgets.QLabel()
        self.preview.setFixedSize(icon_size() + 8, icon_size() + 8)
        self.icon.textChanged.connect(self._update_preview)
        self.short.textChanged.connect(self._update_preview)
        row = QtWidgets.QHBoxLayout()
        row.addWidget(self.icon)
        row.addWidget(pick)
        row.addWidget(browse)
        row.addWidget(self.preview)

        self.code = QtWidgets.QPlainTextEdit(data.get("code", ""))

        lay.addRow("名前 (ツールチップ)", self.label)
        lay.addRow("表示ラベル", self.short)
        lay.addRow("アイコン", row)
        lay.addRow("言語", self.lang)
        lay.addRow("コード", self.code)
        bb = QtWidgets.QDialogButtonBox(
            QtWidgets.QDialogButtonBox.Ok | QtWidgets.QDialogButtonBox.Cancel)
        bb.accepted.connect(self.accept)
        bb.rejected.connect(self.reject)
        lay.addRow(bb)
        self._update_preview()

    def _pick(self):
        dlg = IconPicker(self)
        if _exec(dlg) and dlg.selected():
            self.icon.setText(dlg.selected())

    def _browse(self):
        start = ICON_DIR if os.path.isdir(ICON_DIR) else ""
        path, _ = QtWidgets.QFileDialog.getOpenFileName(
            self, "アイコン選択", start, "Images (*.png *.jpg *.svg *.ico)")
        if path:
            self.icon.setText(path)

    def _update_preview(self):
        ic = resolve_icon(self.icon.text().strip())
        if ic.isNull():
            ic = make_text_icon(self.label.text(), text=not self.short.text().strip())
        sz = icon_size()
        self.preview.setPixmap(ic.pixmap(sz, sz))

    def data(self):
        return {"label": self.label.text().strip(),
                "short": self.short.text().strip(),
                "icon": self.icon.text().strip(),
                "lang": self.lang.currentText(),
                "code": self.code.toPlainText()}


class SettingsDialog(QtWidgets.QDialog):
    def __init__(self, parent=None):
        super(SettingsDialog, self).__init__(parent)
        self.setWindowTitle("表示設定")
        lay = QtWidgets.QFormLayout(self)
        self.size = QtWidgets.QSpinBox()
        self.size.setRange(ICON_MIN, ICON_MAX)
        self.size.setSuffix(" px")
        self.size.setValue(icon_size())
        self.space = QtWidgets.QSpinBox()
        self.space.setRange(SPACING_MIN, SPACING_MAX)
        self.space.setSuffix(" px")
        self.space.setValue(spacing())
        lay.addRow("アイコンサイズ", self.size)
        lay.addRow("アイコンの間隔", self.space)
        reset = QtWidgets.QPushButton("初期値に戻す")
        reset.clicked.connect(self._reset)
        lay.addRow(reset)
        bb = QtWidgets.QDialogButtonBox(
            QtWidgets.QDialogButtonBox.Ok | QtWidgets.QDialogButtonBox.Cancel)
        bb.accepted.connect(self.accept)
        bb.rejected.connect(self.reject)
        lay.addRow(bb)

    def _reset(self):
        self.size.setValue(DEFAULT_SETTINGS["icon_size"])
        self.space.setValue(DEFAULT_SETTINGS["spacing"])

    def values(self):
        return {"icon_size": self.size.value(), "spacing": self.space.value()}


# ----------------------------------------------------------------------
# 横一列シェルフ
# ----------------------------------------------------------------------
class UVQuickDock(QtWidgets.QWidget):
    def __init__(self, parent=None):
        super(UVQuickDock, self).__init__(parent)
        self.setAcceptDrops(True)
        self._buttons = []

        outer = QtWidgets.QVBoxLayout(self)
        outer.setContentsMargins(2, 2, 2, 2)
        self.head = QtWidgets.QHBoxLayout()
        outer.addLayout(self.head)
        outer.addStretch()

        # ＋ (追加)
        self.add_btn = QtWidgets.QToolButton()
        self.add_btn.setText("＋")
        self.add_btn.setToolTip("ボタンを追加")
        self.add_btn.setPopupMode(QtWidgets.QToolButton.InstantPopup)
        m_add = QtWidgets.QMenu(self.add_btn)
        m_add.addAction("UVエディタのメニューから追加...").triggered.connect(
            self.add_from_menu)
        m_add.addAction("空のボタンを追加 (コード直接入力)...").triggered.connect(
            self.add_empty)
        self.add_btn.setMenu(m_add)

        # ⚙ (書き出し/読み込み/設定)
        self.gear_btn = QtWidgets.QToolButton()
        self.gear_btn.setText("⚙")
        self.gear_btn.setToolTip("書き出し / 読み込み / 表示設定")
        self.gear_btn.setPopupMode(QtWidgets.QToolButton.InstantPopup)
        m_gear = QtWidgets.QMenu(self.gear_btn)
        m_gear.addAction("設定を書き出し...").triggered.connect(self.export_config)
        m_gear.addAction("設定を読み込み...").triggered.connect(self.import_config)
        m_gear.addSeparator()
        m_gear.addAction("表示設定 (サイズ・間隔)...").triggered.connect(
            self.edit_settings)
        self.gear_btn.setMenu(m_gear)

        self.head.addWidget(self.add_btn, 0, QtCore.Qt.AlignTop)
        self.head.addWidget(self.gear_btn, 0, QtCore.Qt.AlignTop)

        self.scroll = QtWidgets.QScrollArea()
        self.scroll.setWidgetResizable(True)
        self.scroll.setAcceptDrops(False)
        self.scroll.setFrameShape(QtWidgets.QFrame.NoFrame)
        self.scroll.setVerticalScrollBarPolicy(QtCore.Qt.ScrollBarAlwaysOff)
        self.scroll.setHorizontalScrollBarPolicy(QtCore.Qt.ScrollBarAsNeeded)
        self.head.addWidget(self.scroll, 1)

        self.area = QtWidgets.QWidget()
        self.row = QtWidgets.QHBoxLayout(self.area)
        self.row.setContentsMargins(2, 2, 2, 2)
        self.scroll.setWidget(self.area)
        self.setToolTip("Script Editorのテキストを中ボタンドラッグでここへ")

        self.apply_metrics()

    # ---- サイズ・間隔の反映 ----
    def apply_metrics(self):
        for b in (self.add_btn, self.gear_btn):
            b.setFixedSize(btn_h(), btn_h())
        self.head.setSpacing(spacing())
        self.row.setSpacing(spacing())
        self.scroll.setFixedHeight(btn_h() + 18)
        self.rebuild()

    def _all_actions(self):
        items = list(ACTIONS)
        for i, d in enumerate(_load_custom()):
            label = d.get("label", "?")
            short = d["short"] if "short" in d else _auto_short(label)
            items.append({"label": label, "short": short,
                          "tip": d.get("code", ""), "icon": d.get("icon", ""),
                          "lang": d.get("lang", "Python"),
                          "code": d.get("code", ""),
                          "func": (lambda d=d: _run_code(d.get("lang", "Python"),
                                                         d.get("code", ""))),
                          "custom": True, "index": i})
        return items

    def rebuild(self):
        for b in self._buttons:
            b.deleteLater()
        self._buttons = []
        while self.row.count():
            self.row.takeAt(0)

        sz = icon_size()
        for a in self._all_actions():
            short = a["short"]
            ic = resolve_icon(a["icon"])
            if ic.isNull():
                ic = make_text_icon(a["label"], text=not short)
            b = ShelfButton(short)
            b.setIcon(ic)
            b.setIconSize(QtCore.QSize(sz, sz))
            b.setToolButtonStyle(QtCore.Qt.ToolButtonIconOnly)
            b.setFixedSize(btn_w(), btn_h())
            b.setToolTip(a["label"] + ("\n" + a["tip"] if a["tip"] else ""))
            b.clicked.connect(lambda _=False, a=a: self.run(a))
            if a["custom"]:
                b.setContextMenuPolicy(QtCore.Qt.CustomContextMenu)
                b.customContextMenuRequested.connect(
                    lambda pos, a=a, b=b: self.custom_menu(a, b, pos))
            self.row.addWidget(b)
            self._buttons.append(b)
        self.row.addStretch()

    def run(self, a):
        cmds.undoInfo(openChunk=True)
        try:
            a["func"]()
            if a.get("code"):  # Gキー(Repeat Last)用に履歴へ登録
                try:
                    cmds.repeatLast(
                        addCommand=_to_repeat_string(a["lang"], a["code"]),
                        addCommandLabel=a["label"])
                except Exception as e:
                    print("[UV Quick Dock] repeatLast登録に失敗: {}".format(e))
        except Exception as e:
            cmds.warning("[{}] {}".format(a["label"], e))
        finally:
            cmds.undoInfo(closeChunk=True)

    # ---- 追加 ----
    def add_from_menu(self):
        dlg = MenuImportDialog(self)
        if _exec(dlg):
            new = dlg.results()
            if new:
                items = _load_custom()
                items.extend(new)
                _save_custom(items)
                self.rebuild()

    def add_empty(self):
        dlg = EditDialog({"lang": "Python", "short": ""}, self)
        if _exec(dlg):
            d = dlg.data()
            if d["label"] and d["code"]:
                items = _load_custom()
                items.append(d)
                _save_custom(items)
                self.rebuild()

    # ---- 表示設定 ----
    def edit_settings(self):
        dlg = SettingsDialog(self)
        if _exec(dlg):
            SETTINGS.update(sanitize_settings(dlg.values()))
            save_settings()
            self.apply_metrics()
            try:  # ドック高さの更新を試みる(フラグの有無は未確認)
                cmds.workspaceControl(WS_NAME, e=True, resizeHeight=btn_h() + 30)
            except Exception:
                pass

    # ---- 書き出し / 読み込み ----
    def export_config(self):
        items = _load_custom()
        if not items:
            QtWidgets.QMessageBox.information(self, "書き出し", "登録されたボタンがありません。")
            return
        path, _ = QtWidgets.QFileDialog.getSaveFileName(
            self, "設定を書き出し", "uv_quick_dock_export.json", "UV Quick Dock (*.json)")
        if not path:
            return
        try:
            with open(path, "w", encoding="utf-8") as f:
                json.dump(build_export(items), f, ensure_ascii=False, indent=2)
            print("[UV Quick Dock] 書き出しました: {} ({}個)".format(path, len(items)))
        except Exception as e:
            cmds.warning("書き出しに失敗: {}".format(e))

    def import_config(self):
        path, _ = QtWidgets.QFileDialog.getOpenFileName(
            self, "設定を読み込み", "", "UV Quick Dock (*.json)")
        if not path:
            return
        try:
            buttons, settings = parse_import(path)
        except Exception as e:
            QtWidgets.QMessageBox.warning(self, "読み込み失敗", str(e))
            return
        if not buttons:
            QtWidgets.QMessageBox.information(self, "読み込み", "有効なボタンがありません。")
            return

        box = QtWidgets.QMessageBox(self)
        box.setIcon(QtWidgets.QMessageBox.Warning)
        box.setWindowTitle("読み込み確認")
        box.setText("{}個のボタンを読み込みます。\n"
                    "ボタンを押すと、ファイル内のコードがそのまま実行されます。"
                    "信頼できる相手のファイルだけ読み込んでください。\n"
                    "(下の「詳細」でコードを確認できます)".format(len(buttons)))
        box.setDetailedText("\n\n".join(
            "[{}] ({})\n{}".format(b["label"], b["lang"], b["code"]) for b in buttons))
        b_add = box.addButton("追加", QtWidgets.QMessageBox.AcceptRole)
        b_rep = box.addButton("置換 (現在のボタンを入れ替え)",
                              QtWidgets.QMessageBox.DestructiveRole)
        box.addButton("キャンセル", QtWidgets.QMessageBox.RejectRole)
        _exec(box)
        clicked = box.clickedButton()
        if clicked not in (b_add, b_rep):
            return

        new = materialize_icons(buttons)
        if clicked is b_rep:
            if os.path.exists(USER_JSON):  # 置換前に退避
                shutil.copyfile(USER_JSON, USER_JSON + ".bak")
            items = new
            if settings:
                SETTINGS.update(settings)
                save_settings()
        else:
            items = _load_custom() + new
        _save_custom(items)
        self.apply_metrics()
        print("[UV Quick Dock] 読み込みました: {}個 ({})".format(
            len(new), "置換" if clicked is b_rep else "追加"))

    # ---- 右クリック ----
    def custom_menu(self, a, btn, pos):
        m = QtWidgets.QMenu(btn)
        act_edit = m.addAction("編集")
        act_icon = m.addAction("アイコン変更")
        act_del = m.addAction("削除")
        gp = btn.mapToGlobal(pos)
        chosen = m.exec(gp) if hasattr(m, "exec") else m.exec_(gp)
        items = _load_custom()
        i = a["index"]
        if chosen == act_edit:
            dlg = EditDialog(items[i], self)
            if _exec(dlg) and dlg.data()["code"]:
                items[i] = dlg.data()
                _save_custom(items)
                self.rebuild()
        elif chosen == act_icon:
            dlg = IconPicker(self)
            if _exec(dlg) and dlg.selected():
                items[i]["icon"] = dlg.selected()
                _save_custom(items)
                self.rebuild()
        elif chosen == act_del:
            items.pop(i)
            _save_custom(items)
            self.rebuild()

    # ---- ドラッグ&ドロップ ----
    def dragEnterEvent(self, e):
        if e.mimeData().hasText():
            e.acceptProposedAction()
        else:
            print("[UV Quick Dock] 未対応のドロップ形式: {}".format(
                list(e.mimeData().formats())))

    def dragMoveEvent(self, e):
        if e.mimeData().hasText():
            e.acceptProposedAction()

    def dropEvent(self, e):
        code = e.mimeData().text().strip()
        if not code:
            return
        pos = e.position().toPoint() if hasattr(e, "position") else e.pos()
        x = self.area.mapFrom(self, pos).x()
        idx = len(self._buttons)
        for i, b in enumerate(self._buttons):
            if x < b.geometry().center().x():
                idx = i
                break
        idx = max(0, idx - len(ACTIONS))

        label = _default_label(code)
        items = _load_custom()
        items.insert(idx, {"label": label, "short": _auto_short(label),
                           "icon": "", "lang": _guess_lang(code), "code": code})
        _save_custom(items)
        self.rebuild()
        e.acceptProposedAction()


# ----------------------------------------------------------------------
# ドッキング
# ----------------------------------------------------------------------
def find_uv_editor_control():
    for name in cmds.lsUI(type="workspaceControl") or []:
        low = name.lower()
        if "polytextureplacement" in low or "textureview" in low or "uveditor" in low:
            return name
    return None


def show():
    load_settings()
    if not os.path.isdir(ICON_DIR):
        os.makedirs(ICON_DIR)

    if cmds.workspaceControl(WS_NAME, q=True, exists=True):
        cmds.deleteUI(WS_NAME)
    try:
        mel.eval("TextureViewWindow")
    except Exception:
        pass

    target = find_uv_editor_control()
    kwargs = dict(label="UV Quick Dock", retain=False)
    if target:
        kwargs["dockToControl"] = [target, "top"]
    else:
        kwargs["floating"] = True
        print("UVエディタのworkspaceControlが見つかりません:")
        print(cmds.lsUI(type="workspaceControl"))

    height = btn_h() + 30
    try:
        cmds.workspaceControl(WS_NAME, initialHeight=height,
                              heightProperty="fixed", **kwargs)
    except Exception as e:
        print("[UV Quick Dock] 高さ固定の指定に失敗(通常設定で再試行): {}".format(e))
        if cmds.workspaceControl(WS_NAME, q=True, exists=True):
            cmds.deleteUI(WS_NAME)
        cmds.workspaceControl(WS_NAME, **kwargs)

    ptr = omui.MQtUtil.findControl(WS_NAME)
    parent = wrapInstance(int(ptr), QtWidgets.QWidget)
    parent.layout().addWidget(UVQuickDock())


show()