# -*- coding: utf-8 -*-
"""
UV Quick Dock (horizontal shelf, icon + overlay label)
- 横一列のシェルフ型 / アイコン + ラベル重ね表示
- 「＋」ボタン: UVエディタのメニューから追加 / 空ボタン追加
- Script Editorから中ボタンドラッグ&ドロップでも登録(ドロップ位置に挿入)
- 右クリック: 編集 / アイコン変更 / 削除
"""
import json
import os
import re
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
ICON_DIR = os.path.join(PREF_DIR, "icons", "uv_quick_dock")
ICON_SIZE = 50
BTN_W = 46          # ボタン幅(ラベルが入る幅)
BTN_H = 40          # ボタン高さ
LABEL_PX = 9        # ラベルの文字サイズ(px)
SPACING = 4
PICKER_MAX = 600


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
    pm = QtGui.QPixmap(ICON_SIZE, ICON_SIZE)
    pm.fill(QtGui.QColor(80, 90, 105))
    if text:
        p = QtGui.QPainter(pm)
        p.setPen(QtGui.QColor(235, 235, 235))
        f = p.font()
        f.setBold(True)
        f.setPixelSize(int(ICON_SIZE * 0.45))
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
        f.setPixelSize(LABEL_PX)
        f.setBold(True)
        p.setFont(f)
        fm = QtGui.QFontMetrics(f)
        text = fm.elidedText(self._short, QtCore.Qt.ElideRight, self.width() - 4)
        x = (self.width() - fm.horizontalAdvance(text)) // 2
        y = self.height() - fm.descent() - 3
        p.setPen(QtGui.QColor(0, 0, 0, 230))  # 縁取りで視認性を確保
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


# ----------------------------------------------------------------------
# JSON保存
# ----------------------------------------------------------------------
def _run_code(lang, code):
    if lang == "MEL":
        mel.eval(code)
    else:
        exec(code, {"cmds": cmds, "mel": mel, "__name__": "__uv_custom__"})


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

def _to_repeat_string(lang, code):
    """repeatLast に渡すMEL文字列を作る。Pythonは python("...") で包む"""
    if lang == "MEL":
        return code
    body = "from maya import cmds, mel\n" + code
    esc = (body.replace("\\", "\\\\").replace('"', '\\"')
               .replace("\r", "").replace("\n", "\\n"))
    return 'python("{}")'.format(esc)

def _guess_lang(code):
    """ドロップ登録用の簡易判定。名前だけ('polyMapCut;'等)はMEL、
    Pythonとして構文が通ればPython、通らなければMEL"""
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
# 編集ダイアログ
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
        self.preview.setFixedSize(ICON_SIZE + 8, ICON_SIZE + 8)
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
        self.preview.setPixmap(ic.pixmap(ICON_SIZE, ICON_SIZE))

    def data(self):
        return {"label": self.label.text().strip(),
                "short": self.short.text().strip(),
                "icon": self.icon.text().strip(),
                "lang": self.lang.currentText(),
                "code": self.code.toPlainText()}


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
        head = QtWidgets.QHBoxLayout()
        head.setSpacing(SPACING)
        outer.addLayout(head)
        outer.addStretch()

        add = QtWidgets.QToolButton()
        add.setText("＋")
        add.setFixedSize(BTN_H, BTN_H)
        add.setToolTip("ボタンを追加")
        add.setPopupMode(QtWidgets.QToolButton.InstantPopup)
        menu = QtWidgets.QMenu(add)
        menu.addAction("UVエディタのメニューから追加...").triggered.connect(
            self.add_from_menu)
        menu.addAction("空のボタンを追加 (コード直接入力)...").triggered.connect(
            self.add_empty)
        add.setMenu(menu)
        head.addWidget(add, 0, QtCore.Qt.AlignTop)

        self.scroll = QtWidgets.QScrollArea()
        self.scroll.setWidgetResizable(True)
        self.scroll.setAcceptDrops(False)
        self.scroll.setFrameShape(QtWidgets.QFrame.NoFrame)
        self.scroll.setVerticalScrollBarPolicy(QtCore.Qt.ScrollBarAlwaysOff)
        self.scroll.setHorizontalScrollBarPolicy(QtCore.Qt.ScrollBarAsNeeded)
        self.scroll.setFixedHeight(BTN_H + 10)
        head.addWidget(self.scroll, 1)

        self.area = QtWidgets.QWidget()
        self.row = QtWidgets.QHBoxLayout(self.area)
        self.row.setContentsMargins(2, 2, 2, 2)
        self.row.setSpacing(SPACING)
        self.scroll.setWidget(self.area)
        self.setToolTip("Script Editorのテキストを中ボタンドラッグでここへ")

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

        for a in self._all_actions():
            short = a["short"]
            ic = resolve_icon(a["icon"])
            if ic.isNull():
                ic = make_text_icon(a["label"], text=not short)
            b = ShelfButton(short)
            b.setIcon(ic)
            b.setIconSize(QtCore.QSize(ICON_SIZE, ICON_SIZE))
            b.setToolButtonStyle(QtCore.Qt.ToolButtonIconOnly)
            b.setFixedSize(BTN_W, BTN_H)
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

    height = BTN_H + 30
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