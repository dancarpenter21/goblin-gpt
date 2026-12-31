-- Two rows of 128 RGB cells. Each cell carries three bits, MSB first.
local _, addon = ...
local floor, char = math.floor, string.char
local function number(v)
    if v < 128 then return char(v) end
    return char(128+v%128)..number(floor(v/128))
end
local function word(v)
    return char(v%256, floor(v/256)%256, floor(v/65536)%256, floor(v/16777216)%256)
end
local function checksum(s)
    local a,b=1,0
    for i=1,#s do
        a=(a+s:byte(i))%65521
        b=(a+b)%65521
    end
    return word(a+b*65536)
end
local function text(s) return number(#s)..s end

local bar=CreateFrame("Frame",nil,UIParent)
bar:Hide()
bar:SetFrameStrata("TOOLTIP")
bar:SetSize(384,6)
bar:SetPoint("TOPLEFT",UIParent,"TOPLEFT")
bar:EnableMouse(false)
local function makeCells(parent)
    local cells={}
    for i=0,255 do
        local t=parent:CreateTexture(nil,"ARTWORK")
        t:SetSize(3,3)
        cells[i]=t
    end
    return cells
end
bar.extra={}
local cells,previous=makeCells(bar),{}
local probes,deadline={},nil
local layout={}
local edges={"Top","Right","Bottom","Left"}
local labels={"Compact","25%","50%","75%","Full edge"}
local function position(frame,textures,vertical,count)
    frame.parts=count
    for slot=1,count-1 do
        if not frame.extra[slot] then
            frame.extra[slot]={cells=makeCells(frame),previous={}}
        end
    end
    for slot=0,#frame.extra do
        local set=slot==0 and textures or frame.extra[slot].cells
        for j=0,255 do
            local t=set[j]
            if slot>=count then t:Hide()
            else
                local a,b=384*slot+3*(j%128),3*floor(j/128)
                t:ClearAllPoints()
                t:SetPoint("TOPLEFT",frame,"TOPLEFT",vertical and b or a,vertical and -a or -b)
                t:Show()
            end
        end
    end
end

-- Keep the selected anchor discoverable even when a neighbour limits length.
local function place(edge,pos,preset,w,h,used)
    local vertical=edge%2==0
    local length=vertical and h or w
    local wanted=math.min(16,math.max(1,floor(length*(preset-1)/4/384)))
    local function fit(start,size,depth)
        local x=vertical and (edge==2 and w-6-depth or depth) or start
        local y=vertical and start or (edge==3 and h-6-depth or depth)
        local right,bottom=x+(vertical and 6 or size),y+(vertical and size or 6)
        if x<0 or y<0 or right>w or bottom>h then return end
        for _,r in ipairs(used) do
            if x<r.right and y<r.bottom and right>r.x and bottom>r.y then return end
        end
        return {x=x,y=y,right=right,bottom=bottom}
    end
    for depth=0,12,6 do
        for count=wanted,1,-1 do
            local size=count*384
            local start=pos==1 and 0 or pos==2 and floor((length-size)/2) or length-size
            local r=fit(start,size,depth)
            if not r and vertical and pos~=2 then r=fit(pos==1 and 18 or start-18,size,depth) end
            if r then
                r.count=count
                return r
            end
        end
    end
end
local function fitLayout(w,h)
    -- Reserve the whole bottom band, including any trailing partial page.
    local marketBand={x=0,y=h-6,right=w,bottom=h,count=math.min(16,floor(w/384))}
    local result={[3]=marketBand}
    local used={marketBand}
    for pass=1,2 do
        for i=1,2 do
            local v=layout[i]
            local vertical=v.edge%2==0
            if vertical==(pass==2) then
                local r=place(v.edge,v.pos,v.length,w,h,used)
                if not r then return end
                used[#used+1]=r
                result[i]=r
            end
        end
    end
    return result
end

function addon.marketClearance()
    return "Keep the bottom 6 pixels and the inventory bar clear during AH transfers."
end

local holding=false
local function resize()
    holding=false
    if not addon.linkEnabled then bar:Hide(); return end
    local w,h=GetPhysicalScreenSize()
    if w<384 or h<384 then bar:Hide(); return end
    bar:SetScale(UIParent:GetHeight()/h)
    local fitted=fitLayout(w,h)
    if not fitted then bar:Hide(); return end
    for i,r in ipairs(fitted) do
        local p=probes[i-1]
        if i==1 or p then
            local frame,textures=bar,cells
            if p then frame,textures=p.frame,p.cells end
            frame:ClearAllPoints()
            frame:SetSize(r.right-r.x,r.bottom-r.y)
            frame:SetPoint("TOPLEFT",UIParent,"TOPLEFT",r.x,-r.y)
            position(frame,textures,layout[i].edge%2==0,r.count)
        end
    end
    bar:Show()
end
local function defaultBar(i)
    if i==2 then return {edge=4,pos=1,length=5} end -- Auctions: left edge, top, full length
    return {edge=1,pos=1,length=1} -- Inventory: top edge, left, compact
end
function addon.linkLayout(saved)
    layout=type(saved)=="table" and saved or {}
    layout[3]={edge=3,pos=1,length=5}
    for i=1,2 do
        local v=layout[i]
        if type(v)~="table" or not edges[v.edge] or (v.pos~=1 and v.pos~=2 and v.pos~=3) then
            layout[i]=defaultBar(i)
        end
        if not labels[layout[i].length] then layout[i].length=1 end
    end
    resize()
    return layout
end
addon.linkLayout()
bar:RegisterEvent("UI_SCALE_CHANGED")
bar:RegisterEvent("DISPLAY_SIZE_CHANGED")
bar:RegisterEvent("PLAYER_ENTERING_WORLD")
bar:SetScript("OnEvent",resize)

local function paint(bytes,cells,previous)
    local n=0
    for i=1,96,3 do
        local a,b,c=bytes:byte(i,i+2)
        local v=a*65536+b*256+c
        for shift=21,0,-3 do
            local color=floor(v/2^shift)%8
            if previous[n]~=color then
                cells[n]:SetColorTexture(floor(color/4),floor(color/2)%2,color%2,1)
                previous[n]=color
            end
            n=n+1
        end
    end
end

-- The top size byte is free (all packets are under 16 MiB). Advertise
-- the span and each page's offset so one valid page locates the whole bar.
local function paintPart(frame,textures,colors,slot,body)
    if slot>0 then
        local extra=frame.extra[slot]
        textures,colors=extra.cells,extra.previous
    end
    if frame.parts>1 then
        body=body:sub(1,11)..char((frame.parts-1)*16+slot)..body:sub(13)
    end
    paint(body..checksum(body),textures,colors)
end

-- Reserved diagnostic kinds. Never route synthetic bytes to the ledger.

local function stopProbe()
    deadline=nil
    for _,p in ipairs(probes) do p.frame:Hide() end
end
local function prepareBars()
    for lane=1,2 do
        if not probes[lane] then
            local frame=CreateFrame("Frame",nil,bar)
            frame.extra={}
            frame:SetSize(384,6)
            frame:Hide()
            frame:EnableMouse(false)
            if lane==2 then
                local background=frame:CreateTexture(nil,"BACKGROUND")
                background:SetAllPoints()
                background:SetColorTexture(0,0,0,1)
            end
            probes[lane]={frame=frame,cells=makeCells(frame),previous={}}
        end
        local p=probes[lane]
        p.index=0
        p.frame:Hide()
    end
    resize()
end
function addon.testLink()
    if not addon.linkEnabled then return false end
    prepareBars()
    deadline=GetTime()+30
    return true
end
local function paintProbe()
    if GetTime()>=deadline then stopProbe(); return end
    for lane,p in ipairs(probes) do
        local i=p.index
        local body="GL1"..char(240+lane)..word(i)..string.rep(char((i+lane*71)%256),84)
        for slot=0,p.frame.parts-1 do
            paint(body..checksum(body),slot==0 and p.cells or p.frame.extra[slot].cells,
                slot==0 and p.previous or p.frame.extra[slot].previous)
        end
        p.frame:Show()
        p.index=i+1
    end
end

-- Encode every slot in order, including zeros. No item list or fixed bag sizes.
function addon.linkBag(out,bag,slots)
    out[#out+1]=number(bag+128)..number(slots)
end
function addon.linkSlot(out,info)
    if not info then out[#out+1]=char(0); return end
    if not info.itemID or info.itemID<=0 or not info.stackCount or info.stackCount<1 then
        out.invalid=true
        return
    end
    out[#out+1]=number(info.itemID)..number(2*info.stackCount+(info.isBound and 1 or 0))
    out.ids[info.itemID]=true
end

local streams,sets={},{}
local function queue(kind,data)
    local s=streams[kind]
    if s and s.data==data then s.next=nil; return end
    -- Finish the current cycle even during a burst of bag updates.
    if s and s.index>0 then s.next=data; return end
    streams[kind]={data=data,index=0,header="GL1"..char(kind)..checksum(data)..word(#data)}
end
local function identity()
    return text(UnitName("player"))..text(GetRealmName())
end
-- Kind 6 is a complete owned snapshot. Cache only this session's verified
-- results. Keep the capture time and sequence unchanged on manual replay.
local savedOwned,ownedSeq,owned,pendingOwned={},0,nil,{}
local function scheduleOwned(snapshot)
    pendingOwned[snapshot.house]=snapshot
end
function addon.sendAuctions(house,rows)
    if not addon.linkEnabled or (house~="Faction" and house~="Neutral") or #rows>20000 then return end
    local at=time()
    ownedSeq=ownedSeq+1
    local parts={identity(),text(house),number(at),number(ownedSeq),number(#rows)}
    for _,r in ipairs(rows) do
        for i=1,8 do
            if i~=4 and r[i] and (r[i]<0 or r[i]~=floor(r[i]) or r[i]>9007199254740990) then return end
        end
        parts[#parts+1]=number(r[1])..number(r[2])..number(r[3])..text(r[4])..
            number((r[5] or -1)+1)..number(r[6])..number((r[7] or -1)+1)..number((r[8] or -1)+1)
    end
    local data=table.concat(parts)
    if #data>1048576 then return end
    local snapshot={house=house,at=at,data=data,header="GL1"..char(6)..checksum(data)..word(#data)}
    savedOwned[house],savedOwned.latest=snapshot,snapshot
    scheduleOwned(snapshot)
    return true
end
function addon.replayAuctions(house)
    local snapshot=savedOwned[house=="Unknown" and "latest" or house]
    if not snapshot then return "No complete owned list yet. Open your auctions at the AH." end
    scheduleOwned(snapshot)
    return "Replaying "..snapshot.house.." auctions captured "..(time()-snapshot.at).." seconds ago."
end
local function updateOwned()
    if deadline then return end
    if owned and owned.index>=owned.pages then
        if owned.pass==2 then probes[1].frame:Hide(); owned=nil
        else owned.pass,owned.index=2,0 end
    end
    if not owned then
        local house,snapshot=next(pendingOwned)
        if not house then return end
        pendingOwned[house]=nil
        if not probes[1] then prepareBars() end
        owned={snapshot=snapshot,index=0,pages=math.ceil(#snapshot.data/78),pass=1,start=GetTime()}
    end
    local p,s=probes[1],owned.snapshot
    for slot=0,p.frame.parts-1 do
        local i=math.min(owned.index+slot,owned.pages-1)
        local part=s.data:sub(i*78+1,i*78+78)
        local body=s.header..char(i%256,floor(i/256))..part..string.rep(char(0),78-#part)
        local offset=owned.pass==2 and floor(p.frame.parts/2) or 0
        paintPart(p.frame,p.cells,p.previous,(slot+offset)%p.frame.parts,body)
    end
    p.frame:Show()
    if GetTime()-owned.start>=2 then owned.index=owned.index+p.frame.parts end
end
-- A market packet contains a character, scan key and price-sorted groups.
-- Spread packing work across frames so a full AH does not stall rendering.
local market,packing,marketTick=nil,nil,0
local function packMarket(journal)
    local seq,stamp,total,start=journal:match("^J|(%d+)|(%d+)|(%d+)|()")
    local house=journal:match("|(%a+)$")
    if not seq or (house~="Faction" and house~="Neutral") then return end
    local items,groups,read={},{},0
    local rows={identity(),number(tonumber(seq)),number(tonumber(stamp)),number(tonumber(total)),text(house)}
    for id,size,buy,n in journal:sub(start):gmatch("(%d+),(%d+),(%d+),(%d+)") do
        id=tonumber(id)
        if not groups[id] then groups[id]={}; items[#items+1]=id end
        local group=groups[id]
        group[#group+1]={tonumber(buy),tonumber(size),tonumber(n)}
        read=read+1
        if read%1000==0 then coroutine.yield() end
    end
    table.sort(items)
    local prev=0
    for _,id in ipairs(items) do
        local group=groups[id]
        table.sort(group,function(a,b) return a[1]<b[1] or (a[1]==b[1] and a[2]<b[2]) end)
        rows[#rows+1]=number(id-prev)..number(#group)
        prev=id
        local price=0
        for _,row in ipairs(group) do
            local buy,size,n=unpack(row)
            rows[#rows+1]=number(buy-price)..number(2*size+(n>1 and 1 or 0))..(n>1 and number(n) or "")
            price=buy
            read=read-1
            if read%1000==0 then coroutine.yield() end
        end
        groups[id]=nil
    end
    local data=table.concat(rows)
    if #data>65536*78 then return end
    local pages=math.ceil(#data/78)
    local payload=data..string.rep(char(0),pages*78-#data)
    -- One recovery page per eight data pages. Interleave across 16 groups
    -- so a short burst of lost frames lands in separate groups.
    local sums={}
    for page=0,pages-1 do
        local g=floor(page/128)*16+page%16+1
        local sum=sums[g] or {}
        for j=1,78 do sum[j]=((sum[j] or 0)+payload:byte(page*78+j))%256 end
        sums[g]=sum
        if page%128==0 then coroutine.yield() end
    end
    for i,sum in ipairs(sums) do sums[i]=char(unpack(sum)) end
    return {data=payload,pages=pages,parity=sums,index=0,pass=1,
        header=checksum(data)..word(#data)}
end
local function endMarket()
    market,packing=nil,nil
    if probes[2] and not deadline then probes[2].frame:Hide() end
end
function addon.sendMarket(journal)
    if not addon.linkEnabled or not journal then return false end
    endMarket()
    packing=coroutine.create(function() return packMarket(journal) end)
    return true
end
function addon.stopMarket() endMarket() end
function addon.marketStatus()
    if packing then return "Packing market. "..addon.marketClearance() end
    if market then return "Market pass "..market.pass.."/2: "..floor(100*market.index/(market.pages+#market.parity)).."% sent. "..addon.marketClearance() end
    return "Market idle."
end
local function updateMarket(dt)
    if deadline then return end
    if packing then
        local ok,result=coroutine.resume(packing)
        if ok and coroutine.status(packing)~="dead" then return end
        packing=nil
        if not ok or not result then
            print("GoblinLink: Market encoding failed. Use /reload to sync.")
            return
        end
        market=result
        prepareBars()
        marketTick=-1 -- allow the desktop to locate the new strip
    end
    if not market then return end
    marketTick=marketTick+dt
    if marketTick<0.06 and market.index>0 then return end
    if marketTick>=0 then marketTick=0 end
    local m=market
    if m.index>=m.pages+#m.parity then
        if m.pass==2 then endMarket(); return end
        m.pass,m.index=2,0
    end
    local p=probes[2]
    local total=m.pages+#m.parity
    for slot=0,p.frame.parts-1 do
        -- Repeat the last valid page rather than mixing passes in a short tail.
        local i,kind,part=math.min(m.index,total-1),4
        if i<m.pages then
            part=m.data:sub(i*78+1,i*78+78)
        else
            i,kind=i-m.pages,5
            part=m.parity[i+1]
        end
        local body="GL1"..char(kind)..m.header..char(i%256,floor(i/256))..part
        -- Rotate the repeat so a tooltip covering a few fixed segments
        -- does not erase the same pages twice.
        local offset=m.pass==2 and floor(p.frame.parts/2) or 0
        paintPart(p.frame,p.cells,p.previous,(slot+offset)%p.frame.parts,body)
        m.index=math.min(total,m.index+1)
    end
    p.frame:Show()
end

local urgent
function addon.linkUpdate(kind,out)
    if not addon.linkEnabled or out.invalid then return end
    sets[kind]=out.ids
    local data=identity()..number(time())..number(GetMoney())..table.concat(out)
    queue(kind,data)
    urgent=kind
end

-- Names are optional. Rotate them independently so uncached items never delay counts.
local function names()
    local rows,seen={identity()},{}
    for _,ids in pairs(sets) do
        for id in pairs(ids) do
            local name=not seen[id] and C_Item.GetItemNameByID(id)
            if name and name~="" then
                rows[#rows+1]=number(id)..text(name)
                seen[id]=true
            end
        end
    end
    queue(3,table.concat(rows))
end
local tick,elapsed,age=0,0,10
local rotation={1,2,1,3,2,3}
function addon.setLinkEnabled(enabled)
    stopProbe()
    owned,pendingOwned=nil,{}
    endMarket()
    addon.linkEnabled=enabled
    streams,sets={},{}
    urgent,holding=nil,false
    tick,elapsed,age=0,0,10
    -- Never show a previous transmission while waiting for fresh bags.
    bar:Hide()
    if enabled then
        resize()
        local blank=string.rep(char(0),96)
        paint(blank,cells,previous)
        for _,extra in ipairs(bar.extra or {}) do paint(blank,extra.cells,extra.previous) end
    end
end
bar:SetScript("OnUpdate",function(_,dt)
    updateMarket(dt)
    if not streams[1] and not deadline then return end
    age=age+dt
    elapsed=elapsed+dt
    if elapsed<0.08 then return end
    elapsed=0
    if deadline then paintProbe() else updateOwned() end
    if not streams[1] then return end
    if age>=10 then names(); age=0 end
    tick=tick%#rotation+1
    local now=GetTime()
    local kind=urgent
    urgent=nil
    for i=0,#rotation-1 do
        if kind then break end
        local candidate=rotation[(tick+i-1)%#rotation+1]
        local stream=streams[candidate]
        if stream and (not stream.due or now>=stream.due) then kind=candidate end
    end
    -- Hold one valid bag page between bursts. Repaint only on a change or retry.
    local flags=(market and 128 or 0)+(owned and not deadline and 64 or 0)
    if not kind and holding and previous.flags==flags then return end
    previous.flags=flags
    holding=not kind
    kind=kind or 1
    local s=streams[kind]
    local header=flags>0 and ("GL1"..char(kind+flags)..s.header:sub(5)) or s.header
    local pages=math.ceil(#s.data/78)
    for slot=0,bar.parts-1 do
        local index=math.min(s.index+slot,pages-1)
        local part=s.data:sub(index*78+1,index*78+78)
        local body=header..char(index%256,floor(index/256))..part..string.rep(char(0),78-#part)
        paintPart(bar,cells,previous,slot,body)
    end
    if holding then return end
    s.index=s.index+bar.parts
    if s.index>=pages then
        s.index=0
        s.due=now+(kind==1 and 6 or 10)
        if s.next then queue(kind,s.next); s.next=nil end
    end
end)

-- Each row selects an edge and a position along it.
local editor
function addon.editLink()
    if not editor then
        local f=CreateFrame("Frame",nil,UIParent)
        editor=f
        f:SetSize(536,259)
        f:SetPoint("CENTER")
        f:SetFrameStrata("DIALOG")
        f:EnableMouse(true)
        local bg=f:CreateTexture(nil,"BACKGROUND")
        bg:SetAllPoints()
        bg:SetColorTexture(0.05,0.11,0.12,0.98)
        local function label(text,x,y,font)
            local l=f:CreateFontString(nil,"OVERLAY",font or "GameFontHighlight")
            l:SetPoint("TOPLEFT",x,-y)
            l:SetText(text)
        end
        label("GoblinLink placement",16,14,"GameFontNormalLarge")
        label("Click to cycle. Changes apply to this character.",16,42)
        local size=f:CreateFontString(nil,"OVERLAY","GameFontHighlightSmall")
        size:SetPoint("TOPLEFT",16,-172)
        local clearance=f:CreateFontString(nil,"OVERLAY","GameFontNormalSmall")
        clearance:SetPoint("TOPLEFT",16,-190)
        local function button(x,y,width,text,action)
            local b=CreateFrame("Button",nil,f,"UIPanelButtonTemplate")
            b:SetSize(width,26)
            b:SetPoint("TOPLEFT",x,-y)
            b:SetText(text)
            b:SetScript("OnClick",action)
            return b
        end
        local rows={}
        local function refresh()
            for i,row in ipairs(rows) do
                local v=layout[i]
                row[1]:SetText(edges[v.edge].." edge")
                local positions=v.edge%2==0 and {"Top","Center","Bottom"} or {"Left","Center","Right"}
                row[2]:SetText(positions[v.pos])
                row[3]:SetText(labels[v.length])
            end
            resize()
            local fitted=fitLayout(GetPhysicalScreenSize())
            for i,r in ipairs(fitted or {}) do fitted[i]=i==3 and r.right or r.count*384 end
            size:SetText(fitted and ("Fitted lengths (px):  "..table.concat(fitted,"   /   ")) or "Layout unavailable")
            clearance:SetText(addon.marketClearance())
        end
        for i,name in ipairs({"Inventory","Auction activity"}) do
            local y=66+(i-1)*34
            label(name,16,y+6)
            rows[i]={
                button(153,y,128,"",function() layout[i].edge=layout[i].edge%4+1; refresh() end),
                button(288,y,106,"",function() layout[i].pos=layout[i].pos%3+1; refresh() end)
            }
        end
        label("Market data",16,140)
        label("Bottom edge  /  Full width (fixed)",153,140)
        button(16,211,140,"Preview 30s",function() SlashCmdList.GOBLINGPT("link test") end)
        button(163,211,116,"Reset layout",function()
            for i=1,2 do layout[i]=defaultBar(i) end
            refresh()
        end)
        button(286,211,108,"Done",function() f:Hide() end)
        for i=1,2 do
            rows[i][3]=button(402,66+(i-1)*34,118,"",function()
                layout[i].length=layout[i].length%#labels+1
                refresh()
            end)
        end
        refresh()
    end
    editor:Show()
end
