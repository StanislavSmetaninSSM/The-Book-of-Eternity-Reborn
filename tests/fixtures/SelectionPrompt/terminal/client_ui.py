"""Closed source-shaped main/player predicates for foreground same-PTY client."""
import re
MAIN_CHOICES=('▶️ Продолжить','🌟 Новая игра','📂 Загрузить профиль','Тренировка QTE','Вылазка Дарена','⚙️ Опции','ℹ️ Об игре','🚪 Выход')
MAIN_HEADING='Выберите следующий шаг'
MAIN_FOOTER='↑/↓ • W/S • 1-8 • Enter'
HELD_MAIN_CHOICES=MAIN_CHOICES+('Отменить непринятый ход',)
HELD_MAIN_FOOTER='↑/↓ • W/S • 1-9 • Enter'
_EDGE=r'(?:\x1b\[(?:0|1|2|3|4|9|22|23|24|29)(?:;(?:0|1|2|3|4|9|22|23|24|29))*m)*'
def _line(text):return r' *'+_EDGE+r' *'+re.escape(text)+r' *'+_EDGE+r' *\r?\n'
def main_ready(view,raw,cut,selected):
    return _main_grid_ready(view,raw,cut,selected,MAIN_CHOICES,MAIN_FOOTER,(0,5,7))

def held_main_ready(view,raw,cut,selected):
    # Explicitly separate held-only Continue, Exit or Cancel; no Settings action.
    return _main_grid_ready(view,raw,cut,selected,HELD_MAIN_CHOICES,HELD_MAIN_FOOTER,(0,7,8))

def _main_grid_ready(view,raw,cut,selected,choices,footer,allowed):
    if view.pending or view.cut!=len(raw) or not 0<=cut<len(raw) or selected not in allowed:return False
    try:text=raw[cut:].decode('utf-8')
    except UnicodeError:return False
    # Dynamic hero/status precede the grid. A complete fresh source grid is mandatory.
    rows=[]
    for i,title in enumerate(choices):
        marker='➤ ' if i==selected else '◆ '
        # Spectre styles marker/number separately on unselected rows.
        rows.append(r' *'+_EDGE+r' *'+re.escape(marker.rstrip())+_EDGE+r' '+_EDGE+re.escape(str(i+1)+'. '+title)+r' *'+_EDGE+r' *\r?\n')
    grid=_line(MAIN_HEADING)+r'(?: *\r?\n)*'+''.join(rows)+r' *'+_EDGE+r' *'+re.escape(footer)+r' *'+_EDGE+r' *(?:\r?\n)?$'
    match=re.search(grid,text)
    if not match:return False
    expected=[MAIN_HEADING]+[('➤ ' if i==selected else '◆ ')+str(i+1)+'. '+title for i,title in enumerate(choices)]+[footer]
    cells=[s.strip() for s in view.lines if s.strip()]
    return cells[-len(expected):]==expected

def settings_selection_ready(view,raw,cut,label,status=None):
    """One fresh, acknowledged selected settings row, never an inferred index."""
    if view.pending or view.cut!=len(raw) or not 0<=cut<len(raw):return False
    lines=[line.strip() for line in view.lines if line.strip()]
    if not any('⚙️ Опции' in line for line in lines) or not any('Enter — подтвердить • Esc — назад' in line for line in lines):return False
    selected=[line for line in lines if line.startswith('➤ ')]
    if len(selected)!=1 or label not in selected[0]:return False
    return status is None or selected[0].endswith(': '+status)

def player_ready(view,raw,cut):
    if view.pending or view.cut!=len(raw) or not 0<=cut<len(raw):return False
    try:text=raw[cut:].decode('utf-8')
    except UnicodeError:return False
    if 'Сохранённый черновик' in text or '│' in text[-20:]:return False
    heading=text.rfind('✦ Ваш ход ✦')
    if heading<0:return False
    # Actual System input emits SaveCursor immediately after TextComposer's empty prompt.
    if re.search(r'(?:\r?\n)'+_EDGE+r' > '+_EDGE+r' \x1b\[s$',text) is None:return False
    state=view.cursor
    if state.get('x')!=4 or not 0<=state.get('y',-1)<25:return False
    return view.lines[state['y']]==' >  ' and any('✦ Ваш ход ✦' in line for line in view.lines)
