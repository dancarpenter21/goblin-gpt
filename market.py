from collections import Counter, defaultdict
from datetime import datetime
import re
from pathlib import Path
import time


def money(n):
    gold, rest = divmod(abs(int(n)),10000)
    return f"{'-' if n<0 else ''}{gold}g {rest//100}s {rest%100}c"


class Ledger:
    def __init__(self, text, unit=False, fee=5):
        if not text.strip().startswith('GoblinLedger = {') or not text.rstrip().endswith('}'):
            raise ValueError("Waiting for a complete GoblinLedger export")
        self.names, self.recipes = {}, {}
        self.bags = Counter()
        self.listings = defaultdict(Counter)
        self.scan, expected, count = 0, 0, 0
        self.fee = fee
        self.unit = unit
        for row in re.findall(r'"([HBANRM]\|[^"\r\n]+)"', text):
            kind, *data = row.split('|')
            if kind=='H':
                version, name, realm, stamp, gold = data
                if version!='1':
                    raise ValueError('Unsupported ledger version')
                self.name, self.time, self.gold = f'{name} · {realm}', int(stamp), int(gold)
            elif kind=='N':
                self.names[int(data[0])] = data[1]
            elif kind=='M':
                self.scan, expected = map(int,data)
            elif kind=='B':
                item, n = map(int,data)
                self.bags[item] = n
            elif kind=='A':
                item, n, price = map(int,data)
                if min(item,n,price)<=0:
                    raise ValueError('Invalid listing')
                self.listings[item][n,price*n if unit else price]+=1
                count+=1
            elif kind=='R':
                rid, out, n, *parts = map(int,data)
                if len(parts)%2 or not parts or min(n,*parts)<=0:
                    raise ValueError('Invalid recipe')
                inputs = Counter()
                for item,q in zip(parts[::2], parts[1::2]):
                    inputs[item]+=q
                self.recipes[rid] = (out,n,inputs)
        if not hasattr(self,'name') or count!=expected:
            raise ValueError("Incomplete export")
        self.price = {i:min(cost//qty for qty,cost in levels) for i,levels in self.listings.items()}

    def label(self,i):
        return self.names.get(i,f'Item #{i}')

    def find(self,item):
        if item.isdigit():
            return int(item)
        matches = [i for i,name in self.names.items() if name.casefold().rstrip('s')==item.casefold().strip().rstrip('s')]
        if len(matches)!=1:
            raise ValueError('Choose an exact bag item or item ID.')
        return matches[0]

    def status(self):
        age = max(0,int(time.time()-self.scan)//60)
        return (f'{self.name}  •  Bags {datetime.fromtimestamp(self.time):%b %d %H:%M}  •  '+
                (('Stale · ' if age>=60 else '')+f'AH {age}m ago' if self.scan else 'No AH scan'))

    def plan(self,item='all',budget=-1):
        target = None if item.lower()=='all' else self.find(item)
        if target and self.bags[target]<=0:
            return f'No {self.label(target)} in bags.'
        if not self.scan:
            return 'Open the auction house and use /goblin scan first.'
        gold = self.gold if budget<0 else min(budget,self.gold)
        net = {i:p*(100-self.fee)//100 for i,p in self.price.items()}
        focus = {target} if target else set(self.bags)
        header = [self.status().split('  •  ',1)[1],f'Budget {money(gold)} · {self.fee}% cut · estimated at lowest asks, assuming sale.']
        if target:
            if not net.get(target):
                return f'No buyout for {self.label(target)}. Cannot compare with selling raw.'
            header.append(f'{self.bags[target]} × {self.label(target)} raw after fees: {money(net[target]*self.bags[target])}')
        # Use only forward chains. Each craft consumes a bag item or an earlier output.
        steps, depth, remaining = [], {i:0 for i in focus}, dict(self.recipes)
        skipped = 0
        while remaining:
            available = set(depth)
            before = len(remaining)
            for rid,(out,n,needs) in list(remaining.items()):
                if not available.intersection(needs):
                    continue
                del remaining[rid]
                if not all(net.get(i) for i in [out,*needs]):
                    skipped+=1
                    continue
                rank = 1+max(depth.get(i,0) for i in needs)
                if out in depth and depth[out]<rank and out not in focus:
                    continue
                if out in needs or any(out in prev[2] for prev in steps):
                    continue
                depth[out] = rank
                steps.append((out,n,needs))
            if before==len(remaining):
                break
        if skipped:
            header.append(f'{skipped} recipes skipped for missing prices.')
        if not steps:
            return '\n'.join(header+['No comparable learned crafts. Open professions and sync if needed.'])
        from scipy.optimize import milp, Bounds, LinearConstraint
        from scipy.sparse import lil_matrix
        # Model whole stacks and crafts. Value unused owned stock at its net sale price.
        # Purchases supply deficits only. Never buy the focus material to expand a batch.
        goods = sorted(set().union(*(set(r)|{o} for o,_,r in steps)))
        outputs = {out for out,_,_ in steps}
        anchors = {max((i for i in needs if i in focus),key=lambda i:self.bags[i]//needs[i])
                   for _,_,needs in steps if not outputs.intersection(needs)}
        options = [(i,q,p,k) for i in goods if i not in anchors and i not in outputs and i!=target
                   for (q,p),k in self.listings[i].items() if p<=gold]
        size = len(steps)+len(options)+len(goods)
        idx = {i:j for j,i in enumerate(goods)}
        mat = lil_matrix((len(goods)+1,size))
        caps, objective = [], []
        for j,(out,n,needs) in enumerate(steps):
            mat[idx[out],j]=n
            for i,q in needs.items():
                mat[idx[i],j]=-q
            caps.append(10000)
            objective.append(0.001)
        for j,(i,q,p,k) in enumerate(options,len(steps)):
            mat[idx[i],j]=q
            mat[-1,j]=-p
            caps.append(k)
            objective.append(p)
        for j,i in enumerate(goods,len(steps)+len(options)):
            mat[idx[i],j]=-1
            # Purchased leftovers are not counted as immediate sales.
            caps.append(float('inf') if i in outputs else self.bags[i])
            objective.append(-net[i])
        result = milp(objective,integrality=1,bounds=Bounds(0,caps),
            constraints=LinearConstraint(mat.tocsr(),[-self.bags[i] for i in goods]+[-gold],float('inf')),
            options={'time_limit':4,'mip_rel_gap':0})
        if not result.success:
            return '\n'.join(header+['Could not verify the optimum. Try a single item.'])
        x = list(map(round,result.x))
        stock = self.bags.copy()
        shopping, crafts, cost = [], [], 0
        for count,(i,q,p,_) in zip(x[len(steps):],options):
            if count:
                cost+=p*count
                stock[i]+=q*count
                shopping.append(f'Buy {count} × stack of {q} {self.label(i)} for {money(p*count)} total')
        for count,(out,n,needs) in zip(x,steps):
            if count:
                stock[out]+=n*count
                for i,q in needs.items():
                    stock[i]-=count*q
                crafts.append(f'Craft {count} × {self.label(out)} → {n*count} units')
        if cost>gold or min(stock.values())<0:
            raise ValueError('Plan failed stock validation')
        extra = sum((q-self.bags[i])*net[i] for i,q in zip(goods,x[-len(goods):]))-cost
        if extra<=0:
            return '\n'.join(header+['No priced craft beats selling raw within budget.'])
        sell = [f'Sell {q} × {self.label(i)} at {money(self.price[i])} each'
                for i,q in zip(goods,x[-len(goods):]) if q>0 and (i in outputs or i==target)]
        return '\n'.join(header+[f'Extra vs raw: +{money(extra)}',f'Spend: {money(cost)}']+shopping+crafts+sell)

