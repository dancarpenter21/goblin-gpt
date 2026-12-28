local _, addon = ...
local frame = CreateFrame("Frame")
local AH, T = C_AuctionHouse, C_TradeSkillUI
local db, active, open
-- Full replication shares one account-wide cooldown.
local SCAN_INTERVAL = 15 * 60
local function coolingDown()
    return time() < GoblinGPTNextScan
end
function addon.scanning() return active ~= nil end
local panel = CreateFrame("Frame", nil, UIParent)
panel:SetSize(330, 166)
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
local progress = panel:CreateFontString(nil,"OVERLAY","GameFontNormal")
progress:SetPoint("TOPLEFT",14,-88)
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
local function update(message)
    if message then progress:SetText(message) end
    local count = 0
    for _ in pairs(db.recipes) do count=count+1 end
    local stamp = db.stamp and tonumber(db.stamp:match("^M|(%d+)"))
    local age = stamp and date("%b %d %H:%M", stamp) or "No scan"
    summary:SetText(#(db.bags or {}).." tradable items   /   "..count.." recipes\n"..#db.market.." buyouts   /   "..age)
    local waiting = coolingDown()
    scanButton:SetEnabled(open and not active and not waiting or false)
    scanButton:SetText(active and "Scanning..." or waiting and date("Ready %H:%M:%S", GoblinGPTNextScan) or "Scan AH")
    syncButton:SetEnabled(not active)
end
local function refreshAtExpiry()
    local deadline = GoblinGPTNextScan
    local delay = deadline-time()
    if delay > 0 then
        C_Timer.After(delay,function()
            if deadline == GoblinGPTNextScan and open and not active then update("Scan the auction house?") end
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
local function clean(s) return (s or ""):gsub("[|%c\\"..string.char(34).."]", " ") end
local function remember(id, name)
    if not id or db.names[id] then return end
    name = name or C_Item.GetItemNameByID(id)
    if name then db.names[id] = "N|"..id.."|"..clean(name)
    else C_Item.RequestLoadItemDataByID(id) end
end

local function bags()
    if C_Container.GetContainerNumSlots(0) == 0 then return end
    local counts, bound = {}, {}
    local function readBag(bag)
        for slot=1,C_Container.GetContainerNumSlots(bag) do
            local info = C_Container.GetContainerItemInfo(bag,slot)
            if info and info.itemID then
                local id = info.itemID
                local inventory = info.isBound and bound or counts
                inventory[id] = (inventory[id] or 0) + info.stackCount
                remember(id)
            end
        end
    end
    for bag=0,NUM_BAG_SLOTS do readBag(bag) end
    local reagentBag = Enum and Enum.BagIndex and Enum.BagIndex.ReagentBag
    if reagentBag and reagentBag > NUM_BAG_SLOTS then readBag(reagentBag) end
    addon.observe(counts,bound)
    db.bags = {}
    db.bound = {}
    for id,n in pairs(bound) do table.insert(db.bound,"U|"..id.."|"..n) end
    for id,n in pairs(counts) do table.insert(db.bags,"B|"..id.."|"..n) end
    db.header = table.concat({"H",1,clean(UnitName("player")),clean(GetRealmName()),time(),GetMoney()}, "|")
    update()
end

local function recipes()
    if not T or not T.GetAllRecipeIDs or (T.IsTradeSkillLinked and T.IsTradeSkillLinked()) then return end
    if T.IsTradeSkillGuild and T.IsTradeSkillGuild() then return end
    local ids = T.GetAllRecipeIDs() or {}
    if #ids == 0 then return end
    if T.GetBaseProfessionInfo then
        local profession = T.GetBaseProfessionInfo()
        if profession and profession.professionName then
            local name = clean(profession.professionName)
            db.professions[name] = table.concat({"P",name,profession.skillLevel or "?",profession.maxSkillLevel or "?",time()},"|")
        end
    end
    for _,id in ipairs(ids) do
        local info = T.GetRecipeInfo(id)
        if info then
            db.learned[id] = info.learned and ("L|"..id.."|"..clean(info.name or tostring(id))) or nil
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
    local grouped = {}
    local function chunk()
        if active ~= scan then return end
        local stop = math.min(i+800,total)
        while i<stop do
            local name,_,n,_,_,_,_,_,_,buy,_,_,_,_,_,_,id = AH.GetReplicateItemInfo(i)
            if id and n and n>0 and buy and buy>0 then
                rows[#rows+1] = table.concat({"A",id,n,buy},"|")
                local key=id..","..n..","..buy
                grouped[key]=(grouped[key] or 0)+1
                if name then remember(id,name) end
            end
            i=i+1
        end
        if i<total then
            progress:SetText("Reading listings: "..math.floor(100*i/total).."%  ("..i.."/"..total..")")
            C_Timer.After(0,chunk)
            return
        end
        active=nil
        if #rows==0 then
            addon.record("scan-empty",0,0,0,"unverified")
            update("No buyouts. Previous scan retained.")
            return
        end
        local stamp=time()
        db.scanSeq=(db.scanSeq or 0)+1
        local packed={}
        for key,n in pairs(grouped) do packed[#packed+1]=key..","..n end
        table.insert(db.batch,table.concat({"J",db.scanSeq,stamp,#rows,table.concat(packed,";")},"|"))
        db.market=rows
        db.stamp="M|"..stamp.."|"..#rows.."|"..db.scanSeq
        update("Scan complete.")
        bags()
        say("Scan complete: "..#rows.." listings captured. Type /reload in chat to save them.")
        StaticPopup_Show("GOBLINGPT_SYNC",#rows)
        if SOUNDKIT and SOUNDKIT.READY_CHECK then PlaySound(SOUNDKIT.READY_CHECK) end
    end
    chunk()
end

StaticPopupDialogs.GOBLINGPT_SYNC = {
    text="GoblinGPT captured %d listings. Type /reload in chat to sync with the desktop.",
    button1="Okay", timeout=0, hideOnEscape=true,

}
SLASH_GOBLINGPT1="/goblin"
SlashCmdList.GOBLINGPT=function(msg)
    if msg=="crates" then
        addon.crateLog()
    elseif msg=="status" or msg=="" then
        update()
        panel:Show()
    elseif msg=="sync" then
        if active then say("Still scanning."); return end
        bags()
        StaticPopup_Show("GOBLINGPT_SYNC",#db.market)
    elseif msg=="scan" then
        if not open then say("Open the auction house first. Use /goblin sync for bags only."); return end
        if active then say("Already scanning."); return end
        if coolingDown() then say(date("Next scan at %H:%M:%S.",GoblinGPTNextScan)); return end
        if (addon.crateBusy and addon.crateBusy()) or
            (AH.IsThrottledMessageSystemReady and not AH.IsThrottledMessageSystemReady()) then
            say("Auction house busy. Try again when searches finish.")
            return
        end
        local scan={}
        active=scan
        StaticPopup_Hide("GOBLINGPT_SYNC")
        panel:Show()
        update("Waiting for auction data. Keep the AH open.")
        say("Reading auctions. Keep the auction house open.")
        C_Timer.After(90,function()
            if active==scan and not scan.reading then
                active=nil
                update("No auction data received within 90 seconds.")
                say("Scan timed out. Previous scan retained. "..date("Next scan at %H:%M:%S.",GoblinGPTNextScan))
            end
        end)
        local ok=pcall(AH.ReplicateItems)
        if not ok then
            active=nil
            update("Scan unavailable.")
        elseif not coolingDown() then
            markRequest()
        end
    elseif msg=="reset" then
        db.recipes,db.learned,db.professions,db.recipeTime={},{},{},nil
        update("Recipes cleared. Reopen professions.")
        say("Recipes cleared. Reopen professions.")
    else say("/goblin status • /goblin scan • /goblin sync • /goblin reset") end
end
for _,e in ipairs({"PLAYER_LOGIN","PLAYER_ENTERING_WORLD","BAG_UPDATE_DELAYED","PLAYER_MONEY","TRADE_SKILL_SHOW","TRADE_SKILL_LIST_UPDATE",
    "AUCTION_HOUSE_SHOW","AUCTION_HOUSE_CLOSED","REPLICATE_ITEM_LIST_UPDATE","ITEM_DATA_LOAD_RESULT"}) do
    frame:RegisterEvent(e)
end
frame:SetScript("OnEvent",function(_,e,id,success)
    if e=="PLAYER_LOGIN" then
        playerLabel:SetText(UnitName("player").." - "..GetRealmName())
        GoblinLedger=GoblinLedger or {market={},recipes={},names={}}
        db=GoblinLedger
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
        db.professions=db.professions or {}
        for id in pairs(addon.bundles) do remember(id) end
        update("Open the auction house to scan.")
    elseif not db then return
    elseif e=="PLAYER_ENTERING_WORLD" or e=="BAG_UPDATE_DELAYED" or e=="PLAYER_MONEY" then
        bags()
    elseif e=="TRADE_SKILL_SHOW" or e=="TRADE_SKILL_LIST_UPDATE" then C_Timer.After(0.3,recipes)
    elseif e=="AUCTION_HOUSE_SHOW" then
        open=true
        bags()
        if not active and not coolingDown() then
            update("Scan the auction house?")
            panel:Show()
        elseif not active then
            update("Full scan on cooldown.")
        end
    elseif e=="AUCTION_HOUSE_CLOSED" then
        if active then say("Scan cancelled. Previous scan retained.") end
        open=false; active=nil
        panel:Hide()
        update("Open the auction house to scan.")
    elseif e=="REPLICATE_ITEM_LIST_UPDATE" then received()
    elseif e=="ITEM_DATA_LOAD_RESULT" and success and C_Item.GetItemNameByID(id) then remember(id) end
end)
