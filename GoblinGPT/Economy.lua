local _, addon = ...
local f=CreateFrame("Frame")
local db,clean,remember,inventory,gold,context,untilTime
local AH=C_AuctionHouse
local function record(kind,id,n,copper,detail)
    db.eventSeq=(db.eventSeq or 0)+1
    db.events[#db.events+1]=table.concat({"E",db.eventSeq,time(),kind,id or 0,n or 0,copper or 0,(clean(tostring(detail or "")))},"|")
end
addon.record=record
function addon.startLedger(data,sanitize,cache)
    db,clean,remember=data,sanitize,cache
    db.events=db.events or {}
    db.invoices=db.invoices or {}
    db.owned=db.owned or {}
    local cutoff=time()-60*86400
    for key,stamp in pairs(db.invoices) do if stamp<cutoff then db.invoices[key]=nil end end
    for key,stamp in pairs(db.owned) do if stamp<cutoff then db.owned[key]=nil end end
    local kept={}
    for _,v in ipairs(db.events) do
        if tonumber(v:match("^E|%d+|(%d+)"))>=cutoff then kept[#kept+1]=v end
    end
    db.events=kept
end
local function tag(name,seconds)
    context,untilTime=name,time()+seconds
end
function addon.observe(bags,bound)
    local now={}
    for id,n in pairs(bags) do now[id]=n end
    for id,n in pairs(bound) do now[id]=(now[id] or 0)+n end
    local reason=context and time()<=untilTime and context or "unknown"
    if inventory then
        for id,n in pairs(inventory) do
            local diff=(now[id] or 0)-n
            if diff~=0 then record("bag",id,diff,0,reason) end
        end
        for id,n in pairs(now) do
            if not inventory[id] then record("bag",id,n,0,reason) end
        end
        if GetMoney()~=gold then record("gold",0,0,GetMoney()-gold,reason) end
    end
    inventory,gold=now,GetMoney()
end

-- Inbox indices change on collection. Use invoice facts and occurrence number,
-- never the index, read flag or remaining attached money as the receipt ID.
local function mail()
    if not GetInboxInvoiceInfo then return end
    local seen,present={},{}
    local loaded,total=GetInboxNumItems()
    local complete=total==nil or loaded==total
    for i=1,loaded do
        local _,_,sender,subject,money,_,days=GetInboxHeaderInfo(i)
        local kind,name,party,bid,buy,deposit,fee,_,_,_,qty=GetInboxInvoiceInfo(i)
        if kind=="seller" or kind=="buyer" then
            local key=table.concat({kind,name or "",party or "",bid or 0,buy or 0,qty or 0},":")
            seen[key]=(seen[key] or 0)+1
            key=key..":"..seen[key]
            present[key]=true
            local gross=(bid and bid>0) and bid or buy
            if name and gross and gross>0 and qty and qty>0 and not db.invoices[key] and
                (kind=="buyer" or fee~=nil) then
                local item=GetInboxItemLink(i)
                local id=item and tonumber(item:match("item:(%d+)"))
                if not id then
                    for k,v in pairs(db.names) do
                        if v=="N|"..k.."|"..clean(name) then id=k; break end
                    end
                end
                local sale=kind=="seller"
                record(sale and "sale" or "purchase",id,qty,sale and (gross-fee) or -gross,
                    name.." fee="..(fee or 0).." deposit="..(deposit or 0))
                db.invoices[key]=time()
            end
        elseif subject and days and not kind then
            local key=table.concat({sender or "",subject,math.floor((time()+days*86400)/3600)},":")
            seen[key]=(seen[key] or 0)+1
            key=key..":"..seen[key]
            present[key]=true
            if not db.invoices[key] then
                local link=GetInboxItemLink(i)
                local id=link and tonumber(link:match("item:(%d+)"))
                local _,_,_,count=GetInboxItem(i)
                local label=subject:lower()
                local reason=label:find("^auction expired") and "expired" or
                    label:find("^auction cancel") and "cancelled" or "mail-seen"
                -- Attachment details can arrive on a later MAIL_INBOX_UPDATE.
                if reason=="mail-seen" or (id and count and count>0) then
                    record(reason,id,count,money,"observed inbox")
                    db.invoices[key]=time()
                end
            end
        elseif not subject then complete=false end
    end
    -- Allow a later transaction with identical terms once collection is observed.
    if complete then
        for key in pairs(db.invoices) do
            if not present[key] then db.invoices[key]=nil end
        end
    end
end
local function owned()
    if not AH.GetOwnedAuctionInfo or not AH.GetNumOwnedAuctions then return end
    for i=1,AH.GetNumOwnedAuctions() do
        local a=AH.GetOwnedAuctionInfo(i)
        if a and a.auctionID and a.itemKey and not db.owned[a.auctionID] then
            record("listing",a.itemKey.itemID,a.quantity,a.buyoutAmount or a.unitPrice,
                "auction="..a.auctionID.." deposit="..(a.deposit or "?"))
            db.owned[a.auctionID]=time()
        end
    end
end
local function loot()
    local zone=GetRealZoneText() or ""
    if C_Map and C_Map.GetBestMapForUnit then
        local map=C_Map.GetBestMapForUnit("player")
        local p=map and C_Map.GetPlayerMapPosition(map,"player")
        if p then zone=zone..(" %.1f,%.1f"):format(p.x*100,p.y*100) end
    end
    tag("loot "..zone,5)
    for i=1,GetNumLootItems() do
        local link=GetLootSlotLink(i)
        local id=link and tonumber(link:match("item:(%d+)"))
        if id then
            local _,_,n=GetLootSlotInfo(i)
            remember(id)
            record("loot-seen",id,n,0,zone)
        end
    end
end
-- Capture outgoing mail contents while still on the compose screen. Commit
-- only when the client signals success. Never store recipient or message text.
local pending
local function stageMail()
    pending={money=GetSendMailMoney and GetSendMailMoney() or 0,items={}}
    if not GetSendMailItem or not GetSendMailItemLink then return end
    for i=1,(ATTACHMENTS_MAX_SEND or 12) do
        local link=GetSendMailItemLink(i)
        local id=link and tonumber(link:match("item:(%d+)"))
        if id then
            local _,_,_,count=GetSendMailItem(i)
            pending.items[#pending.items+1]={id,count or 1}
        end
    end
end
local function event(_,e,a,b,c)
    if not db then return end
    if e=="MAIL_INBOX_UPDATE" then mail()
    elseif e=="MAIL_SUCCESS" then tag("mail",5)
    elseif e=="OWNED_AUCTIONS_UPDATED" then owned()
    elseif e=="AUCTION_CANCELED" then record("cancel",0,0,0,a)
    elseif e=="AUCTION_HOUSE_AUCTION_CREATED" then record("posted",0,0,0,a)
    elseif e=="LOOT_OPENED" then loot()
    elseif e=="TRADE_SKILL_ITEM_CRAFTED_RESULT" and type(a)=="table" and a.itemID then
        record("craft",a.itemID,a.quantity or 1,0,a.recipeID or "output")
        tag("craft "..a.itemID,2)
    elseif e=="UNIT_SPELLCAST_SUCCEEDED" and a=="player" and db.recipes[c] then
        local row=db.recipes[c]
        local output,n=row:match("^R|%d+|(%d+)|(%d+)")
        record("recipe",output,n,0,row:gsub("|",","))
        tag("recipe "..c,2)
    elseif e=="CHAT_MSG_LOOT" and a then
        local link=a:match("|Hitem:(%d+)")
        if link and (a:match("^You ") or b==UnitName("player")) then
            local n=tonumber(a:match("|h|r[xX](%d+)")) or 1
            local zone=context and context:match("^loot (.*)") or GetRealZoneText() or ""
            record("received",tonumber(link),n,0,zone)
        end
    elseif e=="MAIL_SEND_INFO_UPDATE" or e=="SEND_MAIL_MONEY_CHANGED" then stageMail()
    elseif e=="MAIL_SEND_SUCCESS" then
        record("mail-sent",0,0,-(pending and pending.money or 0))
        if pending then
            for _,v in ipairs(pending.items) do record("mail-item",v[1],-v[2]) end
        end
        pending=nil
    elseif e=="MAIL_FAILED" or e=="MAIL_CLOSED" then pending=nil; untilTime=time()+1
    elseif e=="TRADE_ACCEPT_UPDATE" and a==1 and b==1 then tag("trade",4)
    elseif e=="MERCHANT_SHOW" then tag("vendor",3600)
    elseif e=="MAIL_SHOW" then tag("mail",3600)
    elseif e=="AUCTION_HOUSE_SHOW" then tag("auction",3600)
    elseif e:find("CLOSED") then untilTime=time()+1 end
end
for _,e in ipairs({"MAIL_FAILED","MAIL_SEND_INFO_UPDATE","SEND_MAIL_MONEY_CHANGED","MAIL_SUCCESS","CHAT_MSG_LOOT","MAIL_INBOX_UPDATE","MAIL_SHOW","MAIL_CLOSED","MAIL_SEND_SUCCESS","OWNED_AUCTIONS_UPDATED",
    "AUCTION_CANCELED","AUCTION_HOUSE_AUCTION_CREATED","LOOT_OPENED","TRADE_SKILL_ITEM_CRAFTED_RESULT",
    "UNIT_SPELLCAST_SUCCEEDED","TRADE_ACCEPT_UPDATE","MERCHANT_SHOW","MERCHANT_CLOSED","AUCTION_HOUSE_SHOW","AUCTION_HOUSE_CLOSED"}) do
    pcall(f.RegisterEvent,f,e)
end
f:SetScript("OnEvent",function(...)
    local ok=pcall(event,...)
    if not ok and db then record("unavailable",0,0,0,select(2,...)) end
end)
