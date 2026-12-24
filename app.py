import html
import os
from pathlib import Path
import sqlite3
import sys
import threading
import time

from PySide6.QtCore import Qt, QTimer, Signal
from PySide6.QtGui import QIcon, QPixmap, QPainter, QColor, QPolygon
from PySide6.QtCore import QPoint
from PySide6.QtWidgets import (QApplication, QWidget, QVBoxLayout, QHBoxLayout,
    QLabel, QPushButton, QTextBrowser, QComboBox, QLineEdit, QCheckBox, QInputDialog)
from advisor import Advisor, HOME
from market import Ledger, money

WOW = Path(os.environ['ProgramFiles(x86)'])/'World of Warcraft/_forever_/WTF/Account'
DEMO = '''GoblinLedger = {
"H|1|Demo|Booty Bay|NOW|50000",
"M|NOW|4",
"N|6359|Firefin Snapper","N|6371|Fire Oil","N|3821|Goldthorn","N|8956|Oil of Immolation",
"B|6359|40","A|6359|1|1000","A|6371|1|3000","A|3821|5|2500","A|8956|1|8000",
"R|1|6371|1|6359|2","R|2|8956|1|6371|1|3821|1",
}'''

def icon():
    pix = QPixmap(64,64)
    pix.fill(Qt.transparent)
    p = QPainter(pix)
    p.setRenderHint(QPainter.Antialiasing)
    p.setPen(Qt.NoPen)
    def poly(color,*points):
        p.setBrush(QColor(color))
        p.drawPolygon(QPolygon([QPoint(*pt) for pt in points]))
    poly('#83bc71',(0,13),(16,20),(23,10),(41,10),(48,20),(64,13),(54,35),(47,37),(41,54),(23,54),(17,37),(10,35))
    poly('#568959',(32,12),(42,11),(49,22),(62,16),(46,36),(40,53),(32,53))
    poly('#193930',(15,22),(31,29),(20,32))
    poly('#193930',(49,22),(33,29),(44,32))
    poly('#ffcd66',(31,25),(37,39),(26,39))
    poly('#f7e8c9',(21,39),(26,46),(23,47))
    poly('#f7e8c9',(43,39),(38,46),(41,47))
    p.end()
    return QIcon(pix)


class Window(QWidget):
    done = Signal(object,object)
    def __init__(self):
        super().__init__()
        self.setWindowTitle('GoblinGPT')
        self.setWindowIcon(icon())
        self.resize(465,655)
        HOME.mkdir(exist_ok=True)
        self.db = sqlite3.connect(HOME/'ledger.sqlite')
        self.db.executescript('''
        CREATE TABLE IF NOT EXISTS snapshots (source TEXT, stamp INTEGER, data TEXT, PRIMARY KEY(source,stamp));
        CREATE TABLE IF NOT EXISTS history (source TEXT, speaker TEXT, message TEXT);
        ''')
        self.bot = self.ledger = None
        self.current = ''
        self.busy = self.online = False
        self.done.connect(self.finished)
        root = QVBoxLayout(self)
        root.setContentsMargins(18,16,18,18)
        root.setSpacing(10)
        def row():
            r = QHBoxLayout()
            root.addLayout(r)
            return r
        def button(label,fn,parent):
            b = QPushButton(label)
            b.clicked.connect(fn)
            parent.addWidget(b)
            return b
        bar = row()
        logo = QLabel()
        logo.setPixmap(icon().pixmap(48,48))
        bar.addWidget(logo)
        bar.addWidget(QLabel('<b style="font-size:21px;color:#ffcf7b">GoblinGPT</b><br>AUCTION HOUSE'),1)
        self.auth = button('Connecting…',self.connect_bot,bar)
        pin = button('Pin',self.pin,bar)
        pin.setCheckable(True)
        controls = row()
        self.characters = QComboBox()
        controls.addWidget(self.characters,1)
        self.units = QComboBox()
        self.units.addItems(['Stack buyout','Unit buyout'])
        controls.addWidget(self.units)
        self.fees = QComboBox()
        self.fees.addItems(['5% cut','15% cut'])
        controls.addWidget(self.fees)
        self.status = QLabel()
        self.status.setWordWrap(True)
        self.status.setTextFormat(Qt.PlainText)
        root.addWidget(self.status)
        self.chat = QTextBrowser()
        root.addWidget(self.chat,1)
        actions = row()
        self.items = QComboBox()
        actions.addWidget(self.items,1)
        self.calc = button('Plan',self.calculate,actions)
        self.edit = button('Adjust',self.adjust,actions)
        self.edit.setToolTip('Change the selected bag quantity, or choose All bags to set a budget.')
        self.reset = button('Reset',self.reload,actions)
        self.input = QLineEdit()
        self.input.setPlaceholderText('Ask your goblin…')
        self.input.returnPressed.connect(self.ask)
        submit = row()
        submit.addWidget(self.input,1)
        self.send = button('Ask',self.ask,submit)
        self.send.setObjectName('primary')
        self.note = QLabel('Checking ChatGPT sign-in…')
        self.note.setWordWrap(True)
        root.addWidget(self.note)
        self.setStyleSheet('''
        QWidget{background:#101c20;color:#e5e9dc;font:14px "Segoe UI"}
        QLabel{color:#a7c4b9;font-size:12px}
        QComboBox,QPushButton,QLineEdit{background:#213439;border:1px solid #385057;padding:7px;border-radius:6px}
        QPushButton:hover,QPushButton:checked{background:#36574b}
        QPushButton:disabled{color:#829794}
        QPushButton#primary{background:#eab763;color:#172026;font-weight:bold;padding:9px 16px}
        QTextBrowser{background:#15262a;border:1px solid #294046;padding:12px;border-radius:9px}
        QLineEdit{padding:10px}
        ''')
        self.characters.currentIndexChanged.connect(self.reload)
        self.units.currentIndexChanged.connect(self.reload)
        self.fees.currentIndexChanged.connect(self.reload)
        self.poll()
        self.timer = QTimer(self)
        self.timer.timeout.connect(self.poll)
        self.timer.start(3000)
        self.connect_bot()

    def pin(self,checked):
        self.setWindowFlag(Qt.WindowStaysOnTopHint,checked)
        self.show()

    def poll(self):
        if self.busy:
            return
        changed = set()
        for path in WOW.glob('*/*/*/SavedVariables/GoblinGPT.lua'):
            try:
                stamp = path.stat().st_mtime_ns
                if self.db.execute('SELECT 1 FROM snapshots WHERE source=? AND stamp=?',(str(path),stamp)).fetchone():
                    continue
                text = path.read_text(encoding='utf-8-sig')
                Ledger(text)
                if path.stat().st_mtime_ns!=stamp:
                    continue
                with self.db:
                    self.db.execute('INSERT OR IGNORE INTO snapshots VALUES (?,?,?)',(str(path),stamp,text))
                    self.db.execute('DELETE FROM snapshots WHERE source=? AND stamp NOT IN (SELECT stamp FROM snapshots WHERE source=? ORDER BY stamp DESC LIMIT 10)',(str(path),str(path)))
                changed.add(str(path))
            except (ValueError,OSError,sqlite3.Error):
                self.note.setText('Incomplete sync. Keeping the previous snapshot.')
        if not self.characters.count() or changed:
            self.characters.blockSignals(True)
            self.characters.clear()
            for source,stamp in self.db.execute('SELECT source,max(stamp) FROM snapshots GROUP BY source ORDER BY 2 DESC'):
                path = Path(source)
                self.characters.addItem(path.parents[1].name+' · '+path.parents[2].name,source)
            self.characters.addItem('Demo · sample prices','demo')
            idx = self.characters.findData(self.current)
            self.characters.setCurrentIndex(max(0,idx) if self.current!='demo' else 0)
            self.characters.blockSignals(False)
            if self.characters.currentData()!=self.current or self.current in changed:
                self.reload()
        self.update_status()

    def update_status(self):
        l = self.ledger
        self.status.setText(l.status()+f'\n{len(l.recipes)} recipes  •  {money(l.gold)}'+('  •  Adjusted' if self.adjusted else ''))

    def reload(self):
        self.current = self.characters.currentData()
        sample = self.current=='demo'
        text = DEMO.replace('NOW',str(int(time.time()))) if sample else self.db.execute(
            'SELECT data FROM snapshots WHERE source=? ORDER BY stamp DESC LIMIT 1',(self.current,)).fetchone()[0]
        self.ledger = Ledger(text,self.units.currentIndex()==1,[5,15][self.fees.currentIndex()])
        self.adjusted = False
        if self.bot:
            self.bot.thread=None
        self.update_status()
        self.items.clear()
        for i in sorted(self.ledger.bags,key=self.ledger.label):
            self.items.addItem(self.ledger.label(i),str(i))
        self.items.addItem('All bags','all')
        self.chat.clear()
        if sample:
            self.show_text('Sample data','Try “What should I do with my Firefin Snappers?” These prices and recipes are fictional.\n\nFor your own data, open your professions, visit the auction house, type /goblin scan and then type /reload in chat.')
        else:
            self.show_text('GoblinGPT','Time is money, friend! Check the stack price and auction cut before trading.')
        for speaker,msg in reversed(self.db.execute('SELECT speaker,message FROM history WHERE source=? ORDER BY rowid DESC LIMIT 30',(self.current,)).fetchall()):
            self.show_text(speaker,msg)
        self.show_text('New session','Pick an item for a local plan or ask your goblin.')

    def show_text(self,speaker,msg,save=False):
        color = '#ffcf7b' if speaker!='You' else '#89d7b2'
        self.chat.append(f'<p style="color:{color}"><b>{html.escape(speaker)}</b></p><p>'+html.escape(msg).replace('\n','<br>')+'</p><br>')
        self.chat.verticalScrollBar().setValue(self.chat.verticalScrollBar().maximum())
        if save:
            with self.db:
                self.db.execute('INSERT INTO history VALUES (?,?,?)',(self.current,speaker,msg))

    def adjust(self):
        item = self.items.currentData()
        if item=='all':
            value,ok = QInputDialog.getInt(self,'Working budget','Copper available',min(self.ledger.gold,2147483647),0,2147483647)
            if ok:
                self.ledger.gold=value
        else:
            value,ok = QInputDialog.getInt(self,'Working inventory',self.items.currentText(),self.ledger.bags[int(item)],0,1000000)
            if ok:
                self.ledger.bags[int(item)]=value
        if ok:
            self.adjusted=True
            if self.bot:
                self.bot.thread=None
            self.update_status()

    def run(self,fn,callback):
        self.busy=True
        for widget in (self.characters,self.units,self.fees,self.calc,self.edit,self.reset,self.send,self.auth):
            widget.setEnabled(False)
        def job():
            try:
                result=fn()
            except Exception as exc:
                result=exc
            self.done.emit(callback,result)
        threading.Thread(target=job,daemon=True).start()

    def finished(self,callback,result):
        self.busy=False
        for widget in (self.characters,self.units,self.fees,self.calc,self.edit,self.reset,self.send,self.auth):
            widget.setEnabled(True)
        self.note.setText('Ask sends your question and relevant plan data to ChatGPT. Plan runs locally.')
        if isinstance(result,Exception):
            self.show_text('GoblinGPT',str(result))
            if not self.bot or self.bot.proc.poll() is not None:
                self.online=False
                self.auth.setText('Reconnect')
                self.bot=None
            elif not self.online:
                self.auth.setText('Sign in')
        else:
            callback(result)

    def connect_bot(self):
        login = self.auth.text()=='Sign in'
        self.note.setText('Checking ChatGPT sign-in…')
        def start():
            if not self.bot:
                self.bot=Advisor()
            return self.bot.signed_in() or (login and self.bot.login())
        def ready(value):
            self.online=value
            self.auth.setText('ChatGPT ✓' if value else 'Sign in')
        self.run(start,ready)

    def calculate(self):
        if self.busy:
            return
        item=self.items.currentData()
        self.note.setText('Comparing crafts with raw sales…')
        self.run(lambda:self.ledger.plan(item),lambda s:self.show_text('Crafting plan',s,True))

    def ask(self):
        q=self.input.text().strip()
        if self.busy or not q:
            return
        if not self.online:
            self.connect_bot()
            return
        self.input.clear()
        self.show_text('You',q,True)
        self.note.setText('Consulting your goblin…')
        context='Fictional demo. ' if self.current=='demo' else ''
        if self.adjusted:
            context+='Working estimates. '
        def lookup(item,budget):
            if item.lower()=='inventory':
                return ', '.join(f'{n} × {self.ledger.label(i)}' for i,n in self.ledger.bags.items()) or 'Empty bags'
            return self.ledger.plan(item,budget)
        self.run(lambda:self.bot.ask(context+q,lookup),lambda s:self.show_text('GoblinGPT',s,True))

    def closeEvent(self,event):
        if self.bot:
            self.bot.close()
        self.db.close()
        event.accept()


if __name__=='__main__':
    app=QApplication(sys.argv)
    if '--self-test' in sys.argv:
        import tempfile
        with tempfile.TemporaryDirectory() as temp:
            HOME=Path(temp)
            WOW=HOME/'Account'
            file=WOW/'sample/realm/hero/SavedVariables/GoblinGPT.lua'
            file.parent.mkdir(parents=True)
            file.write_text(DEMO.replace('NOW',str(int(time.time()))),encoding='utf8')
            window=Window()
            def check():
                if window.busy:
                    QTimer.singleShot(150,check)
                    return
                ok = window.online and window.current==str(file) and '+4g 2s 50c' in window.ledger.plan('6359')
                window.close()
                app.exit(0 if ok else 1)
            QTimer.singleShot(100,check)
            QTimer.singleShot(30000,lambda:app.exit(2))
            sys.exit(app.exec())
    window=Window()
    window.show()
    sys.exit(app.exec())

