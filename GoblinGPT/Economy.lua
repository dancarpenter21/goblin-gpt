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
    db.owned=nil -- replaced by tracked observations
    db.tracked=db.tracked or {}
    db.receipts=db.receipts or {}
    local cutoff=time()-60*86400
    for key,stamp in pairs(db.invoices) do if stamp<cutoff then db.invoices[key]=nil; db.receipts[key]=nil end end
    for key,row in pairs(db.tracked) do if row.at<cutoff then db.tracked[key]=nil end end
    for key in pairs(db.receipts) do if not db.invoices[key] then db.receipts[key]=nil end end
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
local inbox,taking={}
local function stageTake(i,kind)
    local row=inbox[i]
    taking=row and row.kind==kind and row or nil
end
if TakeInboxMoney then hooksecurefunc("TakeInboxMoney",function(i) stageTake(i,"sale") end) end
if TakeInboxItem then hooksecurefunc("TakeInboxItem",function(i) stageTake(i,"return") end) end
local function mail()
    inbox={}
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
                db.receipts[key]=db.eventSeq
            end
            if kind=="seller" and money and money>0 and db.receipts[key] then
                inbox[i]={kind="sale",seq=db.receipts[key],money=money,key=key}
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
                    if reason~="mail-seen" then db.receipts[key]=db.eventSeq end
                end
            end
            if db.receipts[key] then inbox[i]={kind="return",seq=db.receipts[key],key=key} end
        elseif not subject then complete=false end
    end
    -- Allow a later transaction with identical terms once collection is observed.
    if complete then
        for key in pairs(db.invoices) do
            if not present[key] then db.invoices[key]=nil; db.receipts[key]=nil end
        end
    end
end
local function owned(preview)
    if not AH.GetOwnedAuctionInfo or not AH.GetNumOwnedAuctions then return nil,"Owned auction API unavailable." end
    local house=addon.currentHouse()
    local statuses=Enum and Enum.AuctionStatus or {}
    local full=house~="Unknown" and AH.HasFullOwnedAuctionResults and AH.HasFullOwnedAuctionResults()
    local reason
    if house=="Unknown" then reason="Choose /goblin faction or /goblin neutral."
    elseif not AH.HasFullOwnedAuctionResults then reason="Owned results check unavailable."
    elseif not full then reason="Waiting for complete AH results." end
    local seen,rows={},{}
    local count=AH.GetNumOwnedAuctions()
    if not count or count<0 then return nil,"Owned count unavailable." end
    if preview and not full then return nil,reason.." Rows: "..count end
    for i=1,count do
        local a=AH.GetOwnedAuctionInfo(i)
        local key=a and a.auctionID
        local id=a and a.itemKey and a.itemKey.itemID
        -- A partial sale can split one auction into several owned rows.
        -- Preserve every row in the preview, but only journal the first as before.
        local priorItem=seen[key]
        if key and key>0 and id and id>0 and (not priorItem or priorItem==id) and a.quantity and a.quantity>0 then
            seen[key]=id
            local state="listing"
            if a.status~=nil then
                if a.status==statuses.Sold then state="ah-sold"
                elseif a.status==statuses.Expired then state="ah-expired"
                elseif a.status==statuses.Canceled or a.status==statuses.Cancelled then state="ah-cancelled"
                elseif a.status~=statuses.Active then state="ah-unknown" end
            end
            local ask=a.buyoutAmount or a.unitPrice or 0
            local detail="auction="..key.." house="..house.." deposit="..(a.deposit or "?")..
                " status="..(a.status or "?").." basis="..(a.buyoutAmount and "buyout" or "unit")
            if full and addon.linkEnabled then
                rows[i]={key,id,a.quantity,a.status==nil and "ah-unknown" or state,a.buyoutAmount or a.unitPrice,
                    a.buyoutAmount and 1 or (a.unitPrice and 2 or 0),a.deposit,
                    a.timeLeftSeconds and math.max(0,math.floor(a.timeLeftSeconds))}
            end
            local sig=state..":"..a.quantity..":"..ask..":"..detail
            local prev=db.tracked[key]
            if not preview and not priorItem and (not prev or prev.sig~=sig or time()-prev.at>=900) then
                record(state,id,a.quantity,ask,detail.." seconds="..(a.timeLeftSeconds or "?"))
                db.tracked[key]={at=time(),sig=sig,house=house,id=id,open=state=="listing" or state=="ah-unknown"}
                remember(id)
            end
        else
            full=false
            reason=reason or ("Invalid owned row "..i.."/"..count.." (ID "..tostring(key)..", item "..tostring(id)..", quantity "..tostring(a and a.quantity)..", previous item "..tostring(priorItem)..").")
        end
    end
    if full and count==AH.GetNumOwnedAuctions() and AH.HasFullOwnedAuctionResults() then
        local sent=addon.linkEnabled and addon.sendAuctions(house,rows)
        if preview then
            if sent then return count end
            return nil,"Could not encode "..count.." owned rows."
        end
        for key,row in pairs(db.tracked) do
            if row.house==house and row.open and not seen[key] then
                record("missing",row.id,0,0,"auction="..key.." house="..house)
                row.open=false
                row.sig=nil
            end
        end
        if sent then return count end
    end
    return nil,reason or "Owned results changed during capture."
end
function addon.captureOwned()
    local ok,count,reason=pcall(owned,true)
    if not ok then return nil,"Owned read failed: "..tostring(count) end
    return count,reason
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
-- A post call is only an attempt. Attach terms to a subsequent creation
-- signal if exactly one recent request is pending at the same house.
local post
local function stagePost(loc,duration,n,price,basis,bid)
    local ambiguous=post and time()-post.at<10
    post=nil
    local id=C_Item.GetItemID(loc)
    if not id then return end
    local deposit
    if basis=="unit" and AH.CalculateCommodityDeposit then
        deposit=AH.CalculateCommodityDeposit(id,duration,n)
    elseif basis=="buyout" and AH.CalculateItemDeposit then
        deposit=AH.CalculateItemDeposit(loc,duration,n)
    end
    post={at=time(),house=addon.currentHouse(),id=id,n=n,price=price,ambiguous=ambiguous,
        detail=" basis="..basis.." durationIndex="..duration.." deposit="..(deposit or "?").." bid="..(bid or "?")}
end
if AH.PostItem then
    hooksecurefunc(AH,"PostItem",function(loc,d,n,bid,buy) pcall(stagePost,loc,d,n,buy,"buyout",bid) end)
end
if AH.PostCommodity then
    hooksecurefunc(AH,"PostCommodity",function(loc,d,n,price) pcall(stagePost,loc,d,n,price,"unit") end)
end
local function created(key)
    local house=addon.currentHouse()
    local detail="auction="..(key or 0).." house="..house
    local row=post
    post=nil
    if row and (row.ambiguous or time()-row.at>=10 or row.house~=house) then row=nil end
    if row then
        record("posted",row.id,row.n,row.price,detail..row.detail)
        remember(row.id)
    else record("posted",0,0,0,detail) end
    if key and key>0 and not db.tracked[key] then
        db.tracked[key]={at=time(),house=house,id=row and row.id or 0,open=true}
    end
end
local function event(_,e,a,b,c)
    if not db then return end
    if e=="MAIL_INBOX_UPDATE" then mail()
    elseif e=="MAIL_SUCCESS" then
        tag("mail",5)
        if taking then
            record(taking.kind=="sale" and "collected" or "returned",0,0,taking.money,"receipt="..taking.seq)
            -- Identical invoices are numbered in inbox order. Compact the
            -- remaining receipt references when the earlier copy is taken.
            local prefix,index=taking.key:match("^(.*:)(%d+)$")
            index=tonumber(index)
            if db.receipts[taking.key]==taking.seq then
                while db.receipts[prefix..(index+1)] do
                    db.receipts[prefix..index]=db.receipts[prefix..(index+1)]
                    index=index+1
                end
                db.receipts[prefix..index]=nil
            end
            taking=nil
        end
    elseif e=="OWNED_AUCTIONS_UPDATED" then owned()
    elseif e=="AUCTION_CANCELED" then record("cancel",0,0,0,a); addon.refreshAfterTrade()
    elseif e=="AUCTION_HOUSE_AUCTION_CREATED" then created(a); addon.refreshAfterTrade()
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
    elseif e=="MAIL_FAILED" or e=="MAIL_CLOSED" then pending=nil; taking=nil; inbox={}; untilTime=time()+1
    elseif e=="TRADE_ACCEPT_UPDATE" and a==1 and b==1 then tag("trade",4)
    elseif e=="MERCHANT_SHOW" then tag("vendor",3600)
    elseif e=="MAIL_SHOW" then tag("mail",3600)
    elseif e=="AUCTION_HOUSE_SHOW" then tag("auction",3600)
    elseif e:find("CLOSED") then post=nil; untilTime=time()+1 end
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
