local addonName, addon = ...
local frame = CreateFrame("Frame")
local AH, T = C_AuctionHouse, C_TradeSkillUI
local db, active, open, house
local lastAHEvent, lastAHTime
function addon.currentHouse() return open and house or "Unknown" end
local visit=0
local function refreshOwned(attempt)
    if not open or active or not AH.QueryOwnedAuctions then return end
    attempt=attempt or 0
    if AH.IsThrottledMessageSystemReady and not AH.IsThrottledMessageSystemReady() then
        local current=visit
        if attempt<6 then C_Timer.After(0.5,function()
            if current==visit then refreshOwned(attempt+1) end
        end) end
        return
    end
    if AH.RequestMoreOwnedAuctionResults and AH.HasFullOwnedAuctionResults and
        not AH.HasFullOwnedAuctionResults() and AH.GetNumOwnedAuctions and AH.GetNumOwnedAuctions()>0 then
        return pcall(AH.RequestMoreOwnedAuctionResults)
    end
    return pcall(AH.QueryOwnedAuctions,{})
end
local refreshPending=false
function addon.refreshAfterTrade()
    if refreshPending or not open or not addon.linkEnabled then return end
    refreshPending=true
    C_Timer.After(0.5,function()
        refreshPending=false
        if addon.linkEnabled then refreshOwned() end
    end)
end
-- Match localized zone names as well as map IDs. Never infer a house from
-- the player's faction alone (a neutral auctioneer serves both factions).
local function detectHouse()
    local zone = GetRealZoneText and GetRealZoneText()
    if zone=="Stranglethorn Vale" or zone=="Tanaris" or zone=="Winterspring" then return "Neutral" end
    if zone=="Stormwind City" or zone=="Ironforge" or zone=="Darnassus" or
        zone=="Orgrimmar" or zone=="Thunder Bluff" or zone=="Undercity" then return "Faction" end
    local map = C_Map and C_Map.GetBestMapForUnit and C_Map.GetBestMapForUnit("player")
    local function matches(ids)
        for _,id in ipairs(ids) do
            if map == id then return true end
            local info = C_Map and C_Map.GetMapInfo and C_Map.GetMapInfo(id)
            if zone and info and info.name == zone then return true end
        end
    end
    if matches({1434,1446,1452,210,71,83}) then return "Neutral" end
    if matches({1453,1454,1455,1456,1457,1458,84,85,87,88,89,90}) then return "Faction" end
    local place = GetSubZoneText and GetSubZoneText()
    if place=="Booty Bay" or place=="Gadgetzan" or place=="Everlook" then return "Neutral" end
    return "Unknown"
end
local function quote(id,bag,slot)
    local loc = ItemLocation:CreateFromBagAndSlot(bag,slot)
    local kind = AH.GetItemCommodityStatus(loc)
    local costs = {}
    for duration=1,3 do
        local cost
        if kind == Enum.ItemCommodityStatus.Commodity then
            cost = AH.CalculateCommodityDeposit(id,duration,1)
        elseif kind == Enum.ItemCommodityStatus.Item then
            cost = AH.CalculateItemDeposit(loc,duration,1)
        end
        if type(cost)~="number" or cost<0 then return end
        costs[duration]=cost
    end
    return table.concat({"D",house,id,table.concat(costs,"|")},"|")
end
-- Full replication shares one account-wide cooldown across both houses.
local SCAN_INTERVAL = 15 * 60
local function coolingDown()
    return time() < GoblinGPTNextScan
end
function addon.scanning() return active ~= nil end
local panel = CreateFrame("Frame", nil, UIParent)
panel:SetSize(330, 186)
panel:SetPoint("TOP", 0, -100)
panel:SetFrameStrata("DIALOG")
panel:SetMovable(true)
panel:EnableMouse(true)
panel:RegisterForDrag("LeftButton")
panel:SetScript("OnDragStart", panel.StartMoving)
panel:SetScript("OnDragStop", panel.StopMovingOrSizing)
local background = panel:CreateTexture(nil, "BACKGROUND")
background:SetAllPoints()
background:SetColorTexture(0.05,0.11,0.12,0.96)
local title = panel:CreateFontString(nil,"OVERLAY","GameFontNormalLarge")
title:SetPoint("TOPLEFT",14,-12)
title:SetText("GoblinGPT")
local playerLabel = panel:CreateFontString(nil,"OVERLAY","GameFontHighlightSmall")
playerLabel:SetPoint("LEFT",title,"RIGHT",8,0)
playerLabel:SetPoint("RIGHT",panel,"RIGHT",-32,0)
playerLabel:SetWordWrap(false)
local summary = panel:CreateFontString(nil,"OVERLAY","GameFontHighlight")
summary:SetPoint("TOPLEFT",14,-39)
summary:SetJustifyH("LEFT")
local scanLabel = panel:CreateFontString(nil,"OVERLAY","GameFontNormal")
scanLabel:SetPoint("TOPLEFT",14,-78)
local progress = panel:CreateFontString(nil,"OVERLAY","GameFontNormal")
progress:SetPoint("TOPLEFT",14,-108)
progress:SetWidth(302)
progress:SetJustifyH("LEFT")
local close = CreateFrame("Button",nil,panel,"UIPanelCloseButton")
close:SetPoint("TOPRIGHT")
close:SetScript("OnClick",function() panel:Hide() end)
local function button(label,x,command)
    local b = CreateFrame("Button",nil,panel,"UIPanelButtonTemplate")
    b:SetSize(146,25)
    b:SetPoint("BOTTOMLEFT",x,10)
    b:SetText(label)
    b:SetScript("OnClick",function() SlashCmdList.GOBLINGPT(command) end)
    return b
end
local scanButton = button("Scan AH",12,"scan")
local syncButton = button("Sync...",170,"sync")
panel:Hide()
-- Keep scan feedback available without opening an interactive gamepad target.
local scanWindow = CreateFrame("Frame", nil, UIParent)
scanWindow:SetSize(310, 54)
scanWindow:SetPoint("TOP", 0, -100)
scanWindow:SetFrameStrata("DIALOG")
scanWindow:EnableMouse(false)
local backdrop = scanWindow:CreateTexture(nil, "BACKGROUND")
backdrop:SetAllPoints()
backdrop:SetColorTexture(0.05,0.11,0.12,0.96)
local heading = scanWindow:CreateFontString(nil,"OVERLAY","GameFontNormal")
heading:SetPoint("TOPLEFT",12,-9)
local detail = scanWindow:CreateFontString(nil,"OVERLAY","GameFontHighlightSmall")
detail:SetPoint("BOTTOMLEFT",12,10)
local fill = scanWindow:CreateTexture(nil,"ARTWORK")
fill:SetPoint("BOTTOMLEFT")
fill:SetHeight(3)
fill:SetColorTexture(0.56,0.89,0.53,1)
scanWindow:Hide()
local displayedScan
local function refreshScanWindow()
    if displayedScan and not panel:IsShown() then scanWindow:Show() else scanWindow:Hide() end
end
panel:SetScript("OnShow",refreshScanWindow)
panel:SetScript("OnHide",refreshScanWindow)
local function scanStatus(scan,message,fraction)
    displayedScan=scan
    heading:SetText("GoblinGPT   /   "..scan.house.." AH scan")
    detail:SetText(message)
    if fraction then fill:SetWidth(310*fraction); fill:Show() else fill:Hide() end
    refreshScanWindow()
    if active~=scan then
        C_Timer.After(5,function()
            if displayedScan==scan then displayedScan=nil; scanWindow:Hide() end
        end)
    end
end
local scanStamp, lastTick
local function updateAge()
    lastTick = time()
    if not scanStamp then scanLabel:SetText("No AH scan"); return end
    local seconds = math.max(0, lastTick - scanStamp)
    local minutes, hours = math.floor(seconds/60), math.floor(seconds/3600)
    local age = seconds % 60 .. "s"
    if minutes > 0 then age = minutes % 60 .. "m " .. age end
    if hours > 0 then age = hours % 24 .. "h " .. age end
    if hours >= 24 then age = math.floor(hours/24) .. "d " .. age end
    scanLabel:SetText("AH scan: " .. age .. " ago" .. (hours > 0 and " (stale)" or ""))
end
panel:SetScript("OnUpdate",function()
    if scanStamp and time() ~= lastTick then updateAge() end
end)
local function updateSummary()
    local count = 0
    for _ in pairs(db.recipes) do count=count+1 end
    local latestHouse = db.stamp and db.stamp:match("|(%a+)$") or "Unknown"
    local selected = open and house or latestHouse
    local journal = db.latest[selected]
    local stamp, listings
    if journal then
        stamp, listings = journal:match("^J|%d+|(%d+)|(%d+)|")
    elseif db.stamp and selected == latestHouse then
        stamp, listings = db.stamp:match("^M|(%d+)|(%d+)")
    end
    scanStamp = tonumber(stamp)
    updateAge()
    local market = scanStamp and listings.." buyouts   /   "..date("%b %d %H:%M", scanStamp) or "AH"
    summary:SetText(#(db.bags or {}).." tradable items   /   "..count.." recipes\n"..selected.." "..market)
end
local function update(message)
    if message then progress:SetText(message) end
    updateSummary()
    local waiting = coolingDown()
    scanButton:SetEnabled(open and not active and not waiting or false)
    scanButton:SetText(active and "Scanning..." or waiting and date("Ready %H:%M:%S", GoblinGPTNextScan) or "Scan AH")
    syncButton:SetEnabled(not active)
end
local function scanPrompt()
    return house=="Unknown" and "Choose /goblin neutral or /goblin faction before scanning." or
        "Scan the "..house.." auction house?"
end
local function refreshAtExpiry()
    local deadline = GoblinGPTNextScan
    local delay = deadline-time()
    if delay > 0 then
        C_Timer.After(delay,function()
            if deadline == GoblinGPTNextScan and open and not active then update(scanPrompt()) end
        end)
    end
end
local function markRequest()
    -- A timeout or closing the AH doesn't tell us whether the server accepted it.
    GoblinGPTNextScan = time() + SCAN_INTERVAL
    refreshAtExpiry()
    update(open and not active and "Full scan on cooldown." or nil)
end
local function say(s) print("|cff8fe488GoblinGPT|r "..s) end
local function requestOwned()
    local function report(n)
        say("Sending "..n.." owned auction "..(n==1 and "row" or "rows").." ("..house..").")
    end
    if not open then say(addon.replayAuctions("Unknown")); return end
    if house=="Unknown" then say("Choose /goblin faction or /goblin neutral first."); return end
    local count,reason=addon.captureOwned()
    if count then report(count); return end
    if active then say("Wait for the current market scan to finish."); return end
    local current=visit
    say(reason.." Requesting an update.")
    refreshOwned()
    C_Timer.After(4,function()
        if not open or current~=visit or not addon.linkEnabled then return end
        local n,why=addon.captureOwned()
        if n then report(n)
        else say(why) end
    end)
end
local function clean(s) return (s or ""):gsub("[|%c\\"..string.char(34).."]", " ") end
local pendingVendor={}
local function vendor(id,loaded)
    local info=C_Item.GetItemInfo or GetItemInfo
    if not info or (pendingVendor[id] and not loaded) then return end
    local sell=select(11,info(id))
    if type(sell)=="number" and sell>=0 then
        db.vendor[id]="V|"..id.."|"..sell
        pendingVendor[id]=nil
    elseif not loaded then
        db.vendor[id]=nil
        pendingVendor[id]=true
        C_Item.RequestLoadItemDataByID(id)
    end
end
local function remember(id, name)
    if not id or (db.names[id] and db.names[id]~="N|"..id.."|") then return end
    if not name or name=="" then name=C_Item.GetItemNameByID(id) end
    if name and name~="" then db.names[id] = "N|"..id.."|"..clean(name)
    else C_Item.RequestLoadItemDataByID(id) end
end

local slots={"Head","Neck","Shoulders","Shirt","Chest","Waist","Legs","Feet","Wrists","Hands",
    "Finger 1","Finger 2","Trinket 1","Trinket 2","Back","Main hand","Off hand","Ranged","Tabard"}
local function equipment()
    if not GetInventoryItemID then return end
    local rows={"G|Player|"..UnitLevel("player").."|"..clean(UnitClass("player")).."|"..time()}
    for slot,label in ipairs(slots) do
        local id=GetInventoryItemID("player",slot)
        if id and id>0 then
            remember(id)
            local link=GetInventoryItemLink("player",slot)
            local details={}
            if link then
                details[1]=clean(link:match("%[(.-)%]"))
                local stats=C_Item.GetItemStats or GetItemStats
                local ok,values=pcall(stats,link)
                if ok and type(values)=="table" then
                    local attributes={}
                    for key,value in pairs(values) do
                        attributes[#attributes+1]=clean(_G[key] or key).." "..value
                    end
                    table.sort(attributes)
                    details[2]=table.concat(attributes,", ")
                end
            end
            rows[#rows+1]="G|"..label.."|"..id.."|"..table.concat(details," ")
        end
    end
    db.equipment=rows
end

local bankOpen=false
local function readBank()
    local wire=addon.linkEnabled and {ids={}}
    local counts={}
    local function read(bag,first)
        local slots=C_Container.GetContainerNumSlots(bag)
        if not slots or (first and slots<1) then return false end
        if wire then addon.linkBag(wire,bag,slots) end
        for slot=1,slots do
            local info=C_Container.GetContainerItemInfo(bag,slot)
            if wire then addon.linkSlot(wire,info) end
            if info then
                local id=info.itemID
                if not id or not info.stackCount or info.stackCount<1 then return false end
                remember(id)
                local row=counts[id] or {"K",id,0,0}
                local column=info.isBound and 4 or 3
                row[column]=row[column]+info.stackCount
                counts[id]=row
            elseif C_Container.GetContainerItemID and C_Container.GetContainerItemID(bag,slot) then
                return false
            end
        end
        return true
    end
    local index=Enum and Enum.BagIndex
    if index and index.CharacterBankTab_1 then
        local tabs=C_Bank.FetchPurchasedBankTabData(Enum.BankType.Character)
        if not tabs or #tabs==0 then return end
        for i=1,#tabs do
            local bag=index["CharacterBankTab_"..i]
            if not bag or not read(bag,i==1) then return end
        end
    else
        if not read(BANK_CONTAINER or -1,true) then return end
        for i=1,NUM_BANKBAGSLOTS do
            if not read(NUM_BAG_SLOTS+i,false) then return end
        end
    end
    local rows={"K|"..time()}
    for _,row in pairs(counts) do rows[#rows+1]=table.concat(row,"|") end
    if wire then addon.linkUpdate(2,wire) end
    return rows
end
local function captureBank()
    if not bankOpen then return end
    local ok,rows=pcall(readBank)
    if ok and rows then
        db.bank=rows
        return true
    end
end

local function bags(capture,inventoryOnly)
    if not inventoryOnly then equipment() end
    local quotes = capture and {}
    if C_Container.GetContainerNumSlots(0) == 0 then return end
    local counts, bound = {}, {}
    local wire=addon.linkEnabled and {ids={}}
    local function readBag(bag)
        local slots=C_Container.GetContainerNumSlots(bag)
        if wire then addon.linkBag(wire,bag,slots) end
        for slot=1,slots do
            local info = C_Container.GetContainerItemInfo(bag,slot)
            if wire then
                addon.linkSlot(wire,info)
                if not info and C_Container.GetContainerItemID and C_Container.GetContainerItemID(bag,slot) then wire.invalid=true end
            end
            if info and info.itemID then
                local id = info.itemID
                if not db.vendor[id] then vendor(id) end
                if quotes and not info.isBound and not quotes[id] then
                    local ok,row=pcall(quote,id,bag,slot)
                    if ok then quotes[id]=row end
                end
                local inventory = info.isBound and bound or counts
                inventory[id] = (inventory[id] or 0) + info.stackCount
                remember(id)
            end
        end
    end
    for bag=0,NUM_BAG_SLOTS do readBag(bag) end
    local reagentBag = Enum and Enum.BagIndex and Enum.BagIndex.ReagentBag
    if reagentBag and reagentBag > NUM_BAG_SLOTS then readBag(reagentBag) end
    local keyring=Enum and Enum.BagIndex and Enum.BagIndex.Keyring
    if keyring and keyring<0 and C_Container.GetContainerNumSlots(keyring)>0 then readBag(keyring) end
    if wire then addon.linkUpdate(1,wire) end
    if quotes then db.quotes[house]=quotes end
    addon.observe(counts,bound)
    db.bags = {}
    db.bound = {}
    for id,n in pairs(bound) do table.insert(db.bound,"U|"..id.."|"..n) end
    for id,n in pairs(counts) do table.insert(db.bags,"B|"..id.."|"..n) end
    db.header = table.concat({"H",1,clean(UnitName("player")),clean(GetRealmName()),time(),GetMoney()}, "|")
    if panel:IsShown() then updateSummary() end
end

-- Let container UI callbacks finish before reading slots or updating the panel.
-- A money change and several bag notifications can describe the same transfer.
local inventoryPending,bankPending
local function queueInventory(includeBank)
    if includeBank and bankOpen then bankPending=true end
    if inventoryPending then return end
    inventoryPending=true
    C_Timer.After(0,function()
        local readBankNow=bankPending
        inventoryPending,bankPending=nil,nil
        if readBankNow then captureBank() end
        bags(false,true)
    end)
end

local function captureCooldown(id)
    if not T.GetRecipeCooldown then return end
    local ok,left,daily,charges,maximum=pcall(T.GetRecipeCooldown,id)
    if not ok or (left~=nil and type(left)~="number") then return end
    local stamp=time()
    local ready=left and left>0 and stamp+math.ceil(left) or 0
    -- Remember a previously observed single-use timer even when it is ready.
    local previous=db.cooldowns[id]
    if type(maximum)~="number" or maximum<=0 or type(charges)~="number" then
        maximum=(ready>0 or daily==true or (previous and not previous:match("|0|0$"))) and 1 or 0
        charges=ready>0 and 0 or maximum
    end
    db.cooldowns[id]=table.concat({"C",id,stamp,ready,charges,maximum},"|")
end

local function recipes()
    if not T or not T.GetAllRecipeIDs or (T.IsTradeSkillLinked and T.IsTradeSkillLinked()) then return end
    if T.IsTradeSkillGuild and T.IsTradeSkillGuild() then return end
    local ids = T.GetAllRecipeIDs() or {}
    if #ids == 0 then return end
    local professionName="?"
    if T.GetBaseProfessionInfo then
        local profession = T.GetBaseProfessionInfo()
        if profession and profession.professionName then
            local name = clean(profession.professionName)
            professionName=name
            db.professions[name] = table.concat({"P",name,profession.skillLevel or "?",profession.maxSkillLevel or "?",time()},"|")
        end
    end
    for _,id in ipairs(ids) do
        local info = T.GetRecipeInfo(id)
        if info then
            local color=({[0]="orange","yellow","green","gray"})[info.relativeDifficulty] or "unknown"
            db.learned[id] = info.learned and table.concat({"L",id,clean(info.name or tostring(id)),professionName,color},"|") or nil
            if info.learned then captureCooldown(id) else db.cooldowns[id]=nil end
        end
        if info and info.learned and not info.isRecraft and not info.isSalvageRecipe then
            local s = T.GetRecipeSchematic(id,false)
            if s and s.outputItemID and s.outputItemID > 0 then
                local row = {"R",id,s.outputItemID,s.quantityMin or 1}
                remember(s.outputItemID)
                local ok = true
                for _,slot in ipairs(s.reagentSlotSchematics or {}) do
                    local basic = Enum and Enum.CraftingReagentType and Enum.CraftingReagentType.Basic or 1
                    if slot.required or (slot.required == nil and slot.reagentType == basic) then
                        local r = slot.reagents and slot.reagents[1]
                        if not r or not r.itemID or #slot.reagents ~= 1 then ok=false; break end
                        remember(r.itemID)
                        table.insert(row,r.itemID)
                        table.insert(row,slot.quantityRequired or 1)
                    end
                end
                local nextRecipe=ok and #row>4 and table.concat(row,"|") or nil
            if nextRecipe and db.recipeVersions[id]~=table.concat(row,",") then
                addon.record("formula",s.outputItemID,s.quantityMin or 1,0,table.concat(row,","))
                db.recipeVersions[id]=table.concat(row,",")
            end
            db.recipes[id]=nextRecipe
            end
        elseif info then db.recipes[id]=nil end
    end
    db.recipeTime="T|"..time()
    update()
end

local function received()
    if not active or active.reading then return end
    local scan, total, i, rows = active, AH.GetNumReplicateItems(), 0, {}
    scan.reading = true
    local grouped,checked = {},{}
    local function chunk()
        if active ~= scan then return end
        local stop = math.min(i+800,total)
        while i<stop do
            local name,_,n,_,_,_,_,_,_,buy,_,_,_,_,_,_,id = AH.GetReplicateItemInfo(i)
            if id and n and n>0 and buy and buy>0 then
                rows[#rows+1] = table.concat({"A",id,n,buy},"|")
                local key=id..","..n..","..buy
                grouped[key]=(grouped[key] or 0)+1
                if not checked[id] then
                    checked[id]=true
                    vendor(id)
                    remember(id,name)
                end
            end
            i=i+1
        end
        if i<total then
            local message="Reading listings: "..math.floor(100*i/total).."%  ("..i.."/"..total..")"
            progress:SetText(message)
            scanStatus(scan,message,i/total)
            C_Timer.After(0,chunk)
            return
        end
        active=nil
        if #rows==0 then
            addon.record("scan-empty",0,0,0,"unverified")
            update("No buyouts. Previous scan retained.")
            scanStatus(scan,"No buyouts. Previous scan retained.")
            return
        end
        local stamp=time()
        db.scanSeq=(db.scanSeq or 0)+1
        local packed={}
        for key,n in pairs(grouped) do packed[#packed+1]=key..","..n end
        local journal=table.concat({"J",db.scanSeq,stamp,#rows,table.concat(packed,";"),scan.house},"|")
        table.insert(db.batch,journal)
        db.latest[scan.house]=journal
        db.market=rows
        db.stamp="M|"..stamp.."|"..#rows.."|"..db.scanSeq.."|"..scan.house
        update("Scan complete. Type /reload to save.")
        scanStatus(scan,"Scan complete. "..#rows.." buyouts captured.",1)
        db.quotes[scan.house]=nil
        C_Timer.After(0.5,refreshOwned)
        bags(true)
        if addon.sendMarket(journal) then
            update("Sending market. Keep the bars visible.")
            say("Scan complete: "..#rows.." listings. Sending market via GoblinLink. "..addon.marketClearance().." Keep WoW visible and wait for desktop confirmation before /reload.")
        else
            say("Scan complete: "..#rows.." listings captured. Type /reload in chat to save them.")
        end
        if SOUNDKIT and SOUNDKIT.READY_CHECK then PlaySound(SOUNDKIT.READY_CHECK) end
    end
    chunk()
end

SLASH_GOBLINGPT1="/goblin"
SlashCmdList.GOBLINGPT=function(msg)
    msg=msg:lower():match("^%s*(.-)%s*$")
    if msg=="link" or msg:match("^link%s") then
        local mode=msg:match("^link%s*(.*)$")
        if mode=="" then mode=addon.linkEnabled and "off" or "on" end
        if mode=="on" or mode=="off" then
            db.linkOff=mode=="off"
            addon.setLinkEnabled(not db.linkOff)
            if addon.linkEnabled then
                bags()
                if bankOpen then captureBank() end
            end
        elseif mode=="auctions" then
            if not addon.linkEnabled then say("Use /goblin link on first.")
            else requestOwned() end
            return
        elseif mode=="market" then
            local key=open and house or (db.stamp and db.stamp:match("|(%a+)$"))
            if not addon.linkEnabled then say("Use /goblin link on first.")
            elseif addon.sendMarket(db.latest[key]) then say("Replaying "..key.." market. Keep WoW visible. "..addon.marketClearance())
            else say("No saved scan for this house.") end
            return
        elseif mode=="stop" then
            addon.stopMarket()
            say("Market transmission stopped.")
            return
        elseif mode=="layout" then
            addon.editLink()
            return
        elseif mode=="test" then
            if not addon.testLink() then say("Use /goblin link on first."); return end
            bags()
            say("Testing two extra GoblinLink bars for 30 seconds.")
            return
        elseif mode~="status" then
            say("/goblin link [on|off|status|layout|test|auctions|market|stop]")
            return
        end
        say(addon.linkEnabled and "GoblinLink on." or "GoblinLink off.")
        if mode=="status" then say(addon.marketStatus()) end
        if mode=="status" and db.lastBlockedAction then say(db.lastBlockedAction) end
    elseif msg=="neutral" or msg=="faction" then
        if not open or active then say("Open the AH and select a house before scanning."); return end
        house=msg=="neutral" and "Neutral" or "Faction"
        C_Timer.After(0.5,refreshOwned)
        update(house.." AH selected for this visit.")
    elseif msg=="crates" then
        addon.crateStatus()
    elseif msg=="status" or msg=="" then
        update()
        panel:Show()
    elseif msg=="sync" then
        if active then say("Still scanning."); return end
        if bankOpen then
            say(captureBank() and "Character bank captured." or "Bank unavailable. Wait for it to load and sync again.")
        end
        bags()
        say("Snapshot ready. Type /reload to sync with the desktop.")
    elseif msg=="scan" then
        if not open then say("Open the auction house first. Use /goblin sync for bags and gear."); return end
        if active then say("Already scanning."); return end
        if coolingDown() then say(date("Next scan at %H:%M:%S.",GoblinGPTNextScan)); return end
        if (addon.crateBusy and addon.crateBusy()) or
            (AH.IsThrottledMessageSystemReady and not AH.IsThrottledMessageSystemReady()) then
            say("Auction house busy. Try again when searches finish.")
            return
        end
        if house=="Unknown" then say("Select /goblin neutral or /goblin faction before scanning."); return end
        local scan={house=house}
        active=scan
        scanStatus(scan,"Waiting for auction data. Keep the AH open.")
        update("Waiting for auction data. Keep the AH open.")
        say("Reading auctions. Keep the auction house open.")
        C_Timer.After(90,function()
            if active==scan and not scan.reading then
                active=nil
                update("No auction data received within 90 seconds.")
                scanStatus(scan,"Scan timed out. Previous scan retained.")
                say("Scan timed out. Previous scan retained. "..date("Next scan at %H:%M:%S.",GoblinGPTNextScan))
            end
        end)
        local ok=pcall(AH.ReplicateItems)
        if not ok then
            active=nil
            update("Scan unavailable.")
            scanStatus(scan,"Scan unavailable.")
        elseif not coolingDown() then
            markRequest()
        end
    elseif msg=="reset" then
        db.recipes,db.learned,db.professions,db.recipeTime={},{},{},nil
        db.cooldowns={}
        update("Recipes cleared. Reopen professions.")
        say("Recipes cleared. Reopen professions.")
    else say("/goblin link [on|off|status|layout|test|auctions|market|stop] /goblin status • /goblin scan • /goblin sync • /goblin reset") end
end
for _,e in ipairs({"PLAYER_LOGIN","PLAYER_ENTERING_WORLD","PLAYER_EQUIPMENT_CHANGED","BAG_UPDATE_DELAYED","PLAYER_MONEY","TRADE_SKILL_SHOW","TRADE_SKILL_LIST_UPDATE",
    "BANKFRAME_OPENED","BANKFRAME_CLOSED","PLAYERBANKSLOTS_CHANGED","TRADE_SKILL_ITEM_CRAFTED_RESULT",
    "AUCTION_HOUSE_SHOW","AUCTION_HOUSE_CLOSED","REPLICATE_ITEM_LIST_UPDATE","ITEM_DATA_LOAD_RESULT"}) do
    frame:RegisterEvent(e)
end
for _,e in ipairs({"BANK_TABS_CHANGED","BAG_CONTAINER_UPDATE","ADDON_ACTION_BLOCKED","ADDON_ACTION_FORBIDDEN"}) do
    pcall(frame.RegisterEvent,frame,e)
end
frame:SetScript("OnEvent",function(_,e,id,success)
    if e=="PLAYER_LOGIN" then
        playerLabel:SetText(UnitName("player").." - "..GetRealmName())
        GoblinLedger=GoblinLedger or {market={},recipes={},names={}}
        db=GoblinLedger
        -- Forever's gamepad frame handler can call a protected function when
        -- the AH closes. Keep the scan panel manual on affected characters.
        if db.lastBlockedAction and db.lastBlockedAction:find("SetPreferredGamepadInteractTarget",1,true) then
            db.manualAHPanel=true
        end
        if addon.linkLayout then db.linkLayout=addon.linkLayout(db.linkLayout) end
        if addon.setLinkEnabled then addon.setLinkEnabled(not db.linkOff) end
        db.vendor=db.vendor or {}
        pendingVendor={}
        db.latest=db.latest or {}
        db.quotes=db.quotes or {}
        for key,row in pairs(db.latest) do
            if tonumber(row:match("^J|%d+|(%d+)"))<time()-60*86400 then
                db.latest[key],db.quotes[key]=nil,nil
            end
        end
        db.previous={}
        for _,row in ipairs(db.batch or {}) do
            if tonumber(row:match("^J|%d+|(%d+)"))>=time()-60*86400 then
                db.previous[#db.previous+1]=row
            end
        end
        if db.stamp and tonumber(db.stamp:match("^M|(%d+)"))<time()-60*86400 then
            db.stamp=nil
            db.market={}
        end
        db.batch={}
        addon.startLedger(db,clean,remember)
        local last = not GoblinGPTNextScan and db.stamp and tonumber(db.stamp:match("^M|(%d+)"))
        GoblinGPTNextScan = math.max(GoblinGPTNextScan or 0, db.nextScan or 0, last and last+SCAN_INTERVAL or 0)
        db.nextScan=nil
        refreshAtExpiry()
        -- Other addons can consume the same full scan while we're logged in.
        if hooksecurefunc then hooksecurefunc(AH,"ReplicateItems",markRequest) end
        db.recipeVersions=db.recipeVersions or {}
        db.learned=db.learned or {}
        db.cooldowns=db.cooldowns or {}
        db.professions=db.professions or {}
        for id in pairs(addon.bundles) do remember(id) end
        update("Open the auction house to scan.")
    elseif not db then return
    elseif e=="ADDON_ACTION_BLOCKED" or e=="ADDON_ACTION_FORBIDDEN" then
        if id==addonName then
            if tostring(success):find("SetPreferredGamepadInteractTarget",1,true) then db.manualAHPanel=true end
            db.lastBlockedAction=date("%m/%d %H:%M:%S",time()).." "..e.." "..tostring(success)..
                (addon.linkEnabled and " (link on)" or " (link off)")..
                (lastAHEvent and (" "..lastAHEvent.." +"..(time()-lastAHTime).."s") or "")..
                (active and " scanning" or "")..(panel:IsShown() and " panel shown" or " panel hidden")
        end
    elseif e=="BANKFRAME_OPENED" then
        bankOpen=true
        C_Timer.After(0.3,captureBank)
    elseif e=="BANKFRAME_CLOSED" then bankOpen,bankPending=false,nil
    elseif e=="BAG_CONTAINER_UPDATE" then
        if bankOpen then queueInventory(true) end
    elseif e=="PLAYERBANKSLOTS_CHANGED" or e=="BANK_TABS_CHANGED" then captureBank()
    elseif e=="PLAYER_EQUIPMENT_CHANGED" then equipment()
    elseif e=="PLAYER_ENTERING_WORLD" then bags()
    elseif e=="BAG_UPDATE_DELAYED" or e=="PLAYER_MONEY" then
        queueInventory(e=="BAG_UPDATE_DELAYED")
    elseif e=="TRADE_SKILL_SHOW" or e=="TRADE_SKILL_LIST_UPDATE" or e=="TRADE_SKILL_ITEM_CRAFTED_RESULT" then C_Timer.After(0.3,recipes)
    elseif e=="AUCTION_HOUSE_SHOW" then
        visit=visit+1
        lastAHEvent,lastAHTime=e,time()
        open=true
        local ok,detected=pcall(detectHouse)
        house=ok and detected or "Unknown"
        C_Timer.After(1,refreshOwned)
        bags()
        if not active and not coolingDown() then
            update(scanPrompt())
            if db.manualAHPanel then say(scanPrompt().." /goblin scan or /goblin status")
            else panel:Show() end
        elseif not active then
            update("Full scan on cooldown.")
        end
    elseif e=="AUCTION_HOUSE_CLOSED" then
        lastAHEvent,lastAHTime=e,time()
        local cancelled=active
        open=false; active=nil
        if cancelled then
            say("Scan cancelled. Previous scan retained.")
            scanStatus(cancelled,"Scan cancelled. Previous scan retained.")
        end
        if not db.manualAHPanel then panel:Hide() end
        update("Open the auction house to scan.")
    elseif e=="REPLICATE_ITEM_LIST_UPDATE" then received()
    elseif e=="ITEM_DATA_LOAD_RESULT" then
        if pendingVendor[id] then
            pendingVendor[id]=nil
            if success then vendor(id,true) end
        end
        if success and C_Item.GetItemNameByID(id) then remember(id) end
    end
end)
