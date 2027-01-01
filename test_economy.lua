-- Run from the project root in Lua 5.1. No WoW client or user files.
local addon={bundles={}}
local frames={}
local function noop() end
function CreateFrame()
    local f=setmetatable({},{__index=function() return noop end})
    function f:Show() self.visible=true; self:OnShow() end
    function f:Hide() self.visible=false; self:OnHide() end
    function f:IsShown() return self.visible end
    function f:SetEnabled(v) self.enabled=v end
    function f:CreateTexture() return setmetatable({},getmetatable(self)) end
    f.labels={}
    function f:CreateFontString()
        local label=setmetatable({SetText=function(self,text) self.text=text end},getmetatable(self))
        self.labels[#self.labels+1]=label
        return label
    end
    function f:SetScript(name,fn) self[name]=fn end
    frames[#frames+1]=f
    return f
end
local start=os.time()-2000
local clock=start
function time() return clock end
date=os.date
function UnitName() return "Test" end
C_Map={GetBestMapForUnit=function() return 1453 end}
function GetRealmName() return "Test Realm" end
function GetMoney() return 20000 end
C_Item={GetItemNameByID=function() return "Ore" end}
C_Container={GetContainerNumSlots=function() return 1 end,GetContainerItemInfo=noop}
NUM_BAG_SLOTS=0
local timers,requests,popups={},0,0
C_Timer={After=function(delay,fn) timers[delay]=fn end}
StaticPopup_Hide=noop
function hooksecurefunc(obj,key,fn)
    if type(obj)=="string" then obj,key,fn=_G,obj,key end
    local original=obj[key]
    obj[key]=function(...) original(...); fn(...) end
end
SlashCmdList={}
StaticPopupDialogs={}
function StaticPopup_Show() popups=popups+1 end
local count=2
C_AuctionHouse={
    ReplicateItems=function() requests=requests+1 end,
    GetNumReplicateItems=function() return count end,
    GetReplicateItemInfo=function() return "Ore",nil,5,nil,nil,nil,nil,nil,nil,1000,nil,nil,nil,nil,nil,nil,42 end
}
C_TradeSkillUI={}
TakeInboxMoney=noop
TakeInboxItem=noop
C_AuctionHouse.PostItem=noop
C_Item.GetItemID=function() return 42 end
assert(loadfile("GoblinGPT/Economy.lua"))("",addon)
assert(loadfile("GoblinGPT/GoblinGPT.lua"))("GoblinGPT",addon)
assert(loadfile("GoblinGPT/Crates.lua"))
UIParent={GetHeight=function() return 768 end}
function GetPhysicalScreenSize() return 1920,1080 end
assert(loadfile("GoblinGPT/Link.lua"))("",addon)
local strip=frames[#frames]
local function send(e)
    frames[1]:OnEvent(e)
    frames[2]:OnEvent(e)
end
send("PLAYER_LOGIN")
send("AUCTION_HOUSE_SHOW")
local panel,button=frames[3],frames[5]
local scanWindow=frames[7]
local detail=scanWindow.labels[2]
local scanAge=panel.labels[4]
assert(scanAge.text=="No AH scan")
local function scan() SlashCmdList.GOBLINGPT("scan") end
assert(panel.visible and button.enabled and requests==0)
SlashCmdList.GOBLINGPT("auto")
SlashCmdList.GOBLINGPT("")
C_AuctionHouse.IsThrottledMessageSystemReady=function() return false end
scan()
assert(requests==0 and not addon.scanning())
C_AuctionHouse.IsThrottledMessageSystemReady=nil
button:OnClick()
assert(not scanWindow.visible)
scan()
assert(requests==1 and not button.enabled)
local loaded,loads=false,0
function C_Item.GetItemInfo(id)
    if loaded and id==42 then return "Ore",nil,nil,nil,nil,nil,nil,nil,nil,nil,250 end
end
function C_Item.RequestLoadItemDataByID(id) assert(id==42); loads=loads+1 end
send("REPLICATE_ITEM_LIST_UPDATE")
assert(loads==1 and not GoblinLedger.vendor[42])
loaded=true
frames[2]:OnEvent("ITEM_DATA_LOAD_RESULT",42,true)
assert(GoblinLedger.vendor[42]=="V|42|250")
assert(GoblinLedger.batch[1]=="J|1|"..start.."|2|42,5,1000,2|Faction")
assert(scanAge.text=="AH scan: 0s ago")
clock=start+61
panel:OnUpdate(1)
assert(scanAge.text=="AH scan: 1m 1s ago")
SlashCmdList.GOBLINGPT("neutral")
assert(scanAge.text=="No AH scan")
SlashCmdList.GOBLINGPT("faction")
assert(scanAge.text=="AH scan: 1m 1s ago")
clock=start+90062
panel:OnUpdate(1)
assert(scanAge.text=="AH scan: 1d 1h 1m 2s ago (stale)")
clock=start
send("AUCTION_HOUSE_CLOSED")
clock=clock+899
send("AUCTION_HOUSE_SHOW")
scan()
assert(not panel.visible and not button.enabled and requests==1)
clock=clock+1
timers[900]()
assert(not panel.visible and button.enabled and requests==1)
scan()
send("REPLICATE_ITEM_LIST_UPDATE")
assert(#GoblinLedger.batch==2 and popups==0)
clock=clock+900
scan()
send("AUCTION_HOUSE_CLOSED")
send("REPLICATE_ITEM_LIST_UPDATE")
send("AUCTION_HOUSE_SHOW")
scan()
assert(#GoblinLedger.batch==2 and requests==3 and not panel.visible)
send("AUCTION_HOUSE_CLOSED")
function GetInboxNumItems() return 1 end
function GetInboxHeaderInfo() return nil,nil,"AH","Auction successful",1900,nil,29 end
function GetInboxInvoiceInfo() return "seller","Ore","Buyer",2000,2000,10,100,nil,nil,nil,5 end
GetInboxItemLink=noop
send("MAIL_INBOX_UPDATE")
send("MAIL_INBOX_UPDATE")
assert(#GoblinLedger.events==1 and GoblinLedger.events[1]:find("|sale|42|5|1900|"))
send("PLAYER_LOGIN")
assert(#GoblinLedger.previous==2 and #GoblinLedger.batch==0)
send("MAIL_INBOX_UPDATE")
assert(#GoblinLedger.events==1)
print("PASS Lua scan scheduling, cancellation, recovery and invoice replay")
GoblinLedger.recipes[91]="R|91|84|1|42|2"
frames[1]:OnEvent("UNIT_SPELLCAST_SUCCEEDED","player","cast",91)
assert(GoblinLedger.events[2]:find("|recipe|84|1|0|R,91,84,1,42,2"))
frames[1]:OnEvent("TRADE_SKILL_ITEM_CRAFTED_RESULT",{itemID=84,quantity=2,recipeID=91})
assert(GoblinLedger.events[3]:find("|craft|84|2|0|91"))
send("MERCHANT_SHOW")
function GetMoney() return 19000 end
addon.observe({[42]=10},{})
assert(GoblinLedger.events[4]:find("|bag|42|10|0|vendor"))
assert(GoblinLedger.events[5]:find("|gold|0|0|-1000|vendor",1,true))
clock=clock+900
send("AUCTION_HOUSE_SHOW")
count=0
scan()
send("REPLICATE_ITEM_LIST_UPDATE")
assert(#GoblinLedger.market==2 and #GoblinLedger.batch==0)
for _,v in ipairs(GoblinLedger.events) do
    local _,pipes=v:gsub("|","")
    assert(pipes==7,v)
end
print("PASS recipe, yield, vendor context and empty scan protection")
function UnitClass() return "Rogue","ROGUE" end
function UnitLevel() return 28 end
local gloves=42
function GetInventoryItemID(_,slot) if slot==10 then return gloves end end
function GetInventoryItemLink() return "|Hitem:42|h[Gloves]|h" end
function C_Item.GetItemStats() return {Agility=3} end
send("PLAYER_EQUIPMENT_CHANGED")
assert(GoblinLedger.equipment[1]=="G|Player|28|Rogue|"..clock)
assert(GoblinLedger.equipment[2]=="G|Hands|42|Gloves Agility 3")
local oldContainer=C_Container
Enum={BagIndex={CharacterBankTab_1=6,CharacterBankTab_2=7},BankType={Character=0}}
C_Bank={FetchPurchasedBankTabData=function(kind) assert(kind==0); return {{},{}} end}
local bankQty=3
C_Container={
    GetContainerNumSlots=function(bag) return bag==6 and 2 or 1 end,
    GetContainerItemInfo=function(bag,slot)
        if bankQty==0 then return end
        return {itemID=42,stackCount=bankQty,isBound=bag==7}
    end
}
send("BANKFRAME_OPENED")
timers[0.3]()
assert(GoblinLedger.bank[2]=="K|42|6|3")
bankQty=4
send("PLAYERBANKSLOTS_CHANGED")
assert(GoblinLedger.bank[2]=="K|42|8|4")
bankQty=nil
send("PLAYERBANKSLOTS_CHANGED")
assert(GoblinLedger.bank[2]=="K|42|8|4")
send("BANKFRAME_CLOSED")
bankQty=0
send("PLAYERBANKSLOTS_CHANGED")
assert(GoblinLedger.bank[2]=="K|42|8|4")
local function exportLedger(path)
    local f=assert(io.open(path,"w"))
    f:write("GoblinLedger = {\n")
    local function write(value)
        if type(value)=="table" then
            for _,v in pairs(value) do write(v) end
        elseif type(value)=="string" then
            f:write(string.format("%q,\n",value))
        end
    end
    write(GoblinLedger)
    f:write("}")
    f:close()
end
if exportFile then exportLedger(exportFile) end
send("BANKFRAME_OPENED")
timers[0.3]()
assert(#GoblinLedger.bank==1)
send("BANKFRAME_CLOSED")
C_Container=oldContainer
Enum,C_Bank=nil,nil
print("PASS character bank tabs, transfers, incomplete reads, closure and empty bank")
gloves=nil
send("PLAYER_EQUIPMENT_CHANGED")
assert(#GoblinLedger.equipment==1)

send("AUCTION_HOUSE_CLOSED")
clock=clock+900
count=1
C_Map.GetBestMapForUnit=function() return 1446 end
C_Container.GetContainerItemInfo=function() return {itemID=42,stackCount=5} end
ItemLocation={CreateFromBagAndSlot=function() return {} end}
Enum={ItemCommodityStatus={Commodity=1,Item=2}}
C_AuctionHouse.GetItemCommodityStatus=function() return 1 end
C_AuctionHouse.CalculateCommodityDeposit=function(id,d,n) assert(id==42 and n==1); return 50*d end
send("AUCTION_HOUSE_SHOW")
scan()
send("REPLICATE_ITEM_LIST_UPDATE")
assert(GoblinLedger.latest.Neutral:find("|Neutral$") and GoblinLedger.latest.Faction:find("|Faction$"))
assert(GoblinLedger.quotes.Neutral[42]=="D|Neutral|42|50|100|150")
send("AUCTION_HOUSE_CLOSED")
C_Map.GetBestMapForUnit=function() return nil end
clock=clock+901
send("AUCTION_HOUSE_SHOW")
local before=requests
scan()
assert(requests==before)
SlashCmdList.GOBLINGPT("faction")
C_AuctionHouse.GetItemCommodityStatus=function() return 2 end
C_AuctionHouse.CalculateItemDeposit=function(loc,d,n) return 10*d end
scan()
send("REPLICATE_ITEM_LIST_UPDATE")
assert(GoblinLedger.quotes.Faction[42]=="D|Faction|42|10|20|30")
assert(GoblinLedger.quotes.Neutral[42]=="D|Neutral|42|50|100|150")
print("PASS neutral detection, manual fallback and per-house deposit quotes")

local beforeMail=#GoblinLedger.events
local subject="Auction expired: Ore"
function GetInboxHeaderInfo() return nil,nil,"AH",subject,0,nil,29 end
GetInboxInvoiceInfo=noop
GetInboxItem=noop
send("MAIL_INBOX_UPDATE")
assert(#GoblinLedger.events==beforeMail)
function GetInboxItemLink() return "|Hitem:42:0|h[Ore]|h" end
function GetInboxItem() return "Ore",42,nil,3 end
send("MAIL_INBOX_UPDATE")
send("MAIL_INBOX_UPDATE")
assert(#GoblinLedger.events==beforeMail+1 and GoblinLedger.events[beforeMail+1]:find("|expired|42|3|"))
subject="Auction cancelled: Ore"
send("MAIL_INBOX_UPDATE")
assert(GoblinLedger.events[beforeMail+2]:find("|cancelled|42|3|"))
subject="My buff expired"
send("MAIL_INBOX_UPDATE")
assert(GoblinLedger.events[beforeMail+3]:find("|mail%-seen|"))
print("PASS delayed returns, duplicate expiry, cancellation and unrelated mail")

send("AUCTION_HOUSE_CLOSED")
clock=clock+900
C_Map.GetBestMapForUnit=function() return 1453 end
send("AUCTION_HOUSE_SHOW")
scan()
assert(addon.scanning())
clock=clock+90
timers[90]()
assert(not addon.scanning())
send("AUCTION_HOUSE_CLOSED")
send("AUCTION_HOUSE_SHOW")
assert(not panel.visible and not button.enabled)
send("AUCTION_HOUSE_CLOSED")
clock=clock+810
C_AuctionHouse.ReplicateItems() -- Another addon consumes the shared cooldown.
GoblinLedger=nil
send("PLAYER_LOGIN")
send("AUCTION_HOUSE_SHOW")
before=requests
scan()
assert(not panel.visible and requests==before)
clock=clock+900
send("AUCTION_HOUSE_CLOSED")
send("AUCTION_HOUSE_SHOW")
assert(panel.visible and button.enabled and requests==before)
print("PASS timeout, other addon and account-wide cooldown")

function C_TradeSkillUI.GetAllRecipeIDs() return {10} end
function C_TradeSkillUI.GetBaseProfessionInfo() return {professionName="Leatherworking",skillLevel=50,maxSkillLevel=75} end
function C_TradeSkillUI.GetRecipeInfo() return {learned=true,name="Gloves",relativeDifficulty=0} end
function C_TradeSkillUI.GetRecipeSchematic() end
send("TRADE_SKILL_SHOW")
timers[0.3]()
assert(GoblinLedger.learned[10]=="L|10|Gloves|Leatherworking|orange")
assert(not GoblinLedger.cooldowns[10])
function C_TradeSkillUI.GetRecipeCooldown() return 60.2,false,2,3 end
send("TRADE_SKILL_LIST_UPDATE")
timers[0.3]()
assert(GoblinLedger.cooldowns[10]=="C|10|"..clock.."|"..(clock+61).."|2|3")
function C_TradeSkillUI.GetRecipeCooldown() return 300 end
send("TRADE_SKILL_ITEM_CRAFTED_RESULT")
timers[0.3]()
assert(GoblinLedger.cooldowns[10]=="C|10|"..clock.."|"..(clock+300).."|0|1")
function C_TradeSkillUI.GetRecipeCooldown() end
send("TRADE_SKILL_LIST_UPDATE")
timers[0.3]()
assert(GoblinLedger.cooldowns[10]=="C|10|"..clock.."|0|1|1")
print("PASS equipped gear, unequip and recipe context")

local ah=C_AuctionHouse
ah.CalculateItemDeposit=function() return 10 end
ah.PostItem({},2,5,nil,2000)
frames[1]:OnEvent("AUCTION_HOUSE_AUCTION_CREATED",90)
local events=GoblinLedger.events
assert(events[#events]:find("|posted|42|5|2000|"))
send("AUCTION_HOUSE_CLOSED")
send("AUCTION_HOUSE_SHOW")
local queries=0
ah.QueryOwnedAuctions=function() queries=queries+1 end
timers[1]()
assert(queries==1)
Enum.AuctionStatus={Active=0,Sold=1}
local owned={{auctionID=90,itemKey={itemID=42},status=0,quantity=5,buyoutAmount=2000,timeLeftSeconds=1200}}
ah.GetNumOwnedAuctions=function() return #owned end
ah.GetOwnedAuctionInfo=function(i) return owned[i] end
local snapshots={}
local originalSend=addon.sendAuctions
addon.sendAuctions=function(house,rows)
    snapshots[#snapshots+1]=rows
    originalSend(house,rows)
end
local full=false
ah.HasFullOwnedAuctionResults=function() return full end
send("OWNED_AUCTIONS_UPDATED")
local first=#events
assert(events[first]:find("|listing|42|5|2000|"))
send("OWNED_AUCTIONS_UPDATED")
local row=owned[1]
owned={}
send("OWNED_AUCTIONS_UPDATED")
assert(#events==first and #snapshots==0)
full=true
send("OWNED_AUCTIONS_UPDATED")
assert(events[first+1]:find("|missing|") and #snapshots==1 and #snapshots[1]==0)
row.status=1
owned={row}
send("OWNED_AUCTIONS_UPDATED")
send("OWNED_AUCTIONS_UPDATED")
assert(#events==first+2 and events[#events]:find("|ah%-sold|"))
assert(#snapshots==3 and snapshots[3][1][4]=="ah-sold")
owned={row,{auctionID=90,itemKey={itemID=42},quantity=1,status=1,buyoutAmount=400}}
send("OWNED_AUCTIONS_UPDATED")
assert(#snapshots==4 and #snapshots[4]==2 and snapshots[4][2][3]==1 and #events==first+2)
owned[2].status=0
send("OWNED_AUCTIONS_UPDATED")
assert(#snapshots==5 and snapshots[5][2][4]=="listing" and #events==first+2)
owned[2].itemKey.itemID=43
send("OWNED_AUCTIONS_UPDATED")
assert(#snapshots==5)
addon.sendAuctions=originalSend
local n,why=addon.captureOwned()
assert(not n and why:find("previous item 42"))
owned={row}
row.timeLeftSeconds=-1
assert(addon.captureOwned()==1 and #events==first+2)
local ready=ah.IsThrottledMessageSystemReady
ah.IsThrottledMessageSystemReady=function() return false end
full=false
SlashCmdList.GOBLINGPT("link auctions")
assert(queries==1)
ah.IsThrottledMessageSystemReady=function() return true end
timers[0.5]()
assert(queries==2)
full=true
timers[4]()
assert(#events==first+2)
ah.IsThrottledMessageSystemReady=ready
print("PASS split auctions, conflicting items, manual owned capture and throttled query retry")
function GetInboxHeaderInfo() return nil,nil,"AH","Auction successful",1910,nil,29 end
function GetInboxInvoiceInfo() return "seller","Ore","Buyer",2000,2000,10,100,nil,nil,nil,5 end
send("MAIL_INBOX_UPDATE")
local receipt=GoblinLedger.eventSeq
TakeInboxMoney(1)
send("MAIL_FAILED")
send("MAIL_SUCCESS")
assert(GoblinLedger.eventSeq==receipt)
send("MAIL_INBOX_UPDATE")
TakeInboxMoney(1)
send("MAIL_SUCCESS")
assert(events[#events]:find("|collected|0|0|1910|receipt="..receipt))
print("PASS posting terms, full ownership, sale and collection")

if exportFile then exportLedger(exportFile..".auctions") end
local messages=2
function GetInboxNumItems() return messages,messages end
function GetInboxInvoiceInfo() return "seller","Ore","Another",3000,3000,10,150,nil,nil,nil,5 end
local prior=#events
send("MAIL_INBOX_UPDATE")
send("MAIL_INBOX_UPDATE")
assert(#events==prior+2)
TakeInboxMoney(1)
send("MAIL_SUCCESS")
messages=1
send("MAIL_INBOX_UPDATE")
TakeInboxMoney(1)
send("MAIL_SUCCESS")
assert(#events==prior+4 and events[prior+3]:find("receipt="..(prior+1)) and events[prior+4]:find("receipt="..(prior+2)))
print("PASS separate identical invoices and collections")

assert(strip.visible and addon.linkEnabled)
local reads=0
local readSlot=C_Container.GetContainerItemInfo
C_Container.GetContainerItemInfo=function(bag,slot)
    assert(bag==0,"Read a bank slot after closing the bank")
    reads=reads+1
    return {itemID=42,stackCount=7}
end
send("BANKFRAME_OPENED")
send("BAG_CONTAINER_UPDATE")
local pending=assert(timers[0])
send("BAG_UPDATE_DELAYED")
send("PLAYER_MONEY")
send("BANKFRAME_CLOSED")
assert(reads==0 and timers[0]==pending)
pending()
assert(reads==1 and GoblinLedger.bags[1]=="B|42|7")
C_Container.GetContainerItemInfo=readSlot
frames[2]:OnEvent("ADDON_ACTION_FORBIDDEN","GoblinGPT","ExampleAction()")
frames[2]:OnEvent("ADDON_ACTION_BLOCKED","OtherAddon","OtherAction()")
assert(GoblinLedger.lastBlockedAction:find("ExampleAction() (link on)",1,true))
print("PASS deferred inventory, closed bank and blocked action attribution")
SlashCmdList.GOBLINGPT("link off")
assert(not strip.visible and GoblinLedger.linkOff)
local enable=button.SetEnabled
button.SetEnabled=function() error("Bag update changed an auction button") end
panel:Show()
send("BAG_UPDATE_DELAYED")
assert(timers[0]~=pending)
timers[0]()
button.SetEnabled=enable
strip:OnEvent("DISPLAY_SIZE_CHANGED")
assert(not strip.visible)
SlashCmdList.GOBLINGPT("link status")
assert(not strip.visible)
SlashCmdList.GOBLINGPT("link")
assert(strip.visible and not GoblinLedger.linkOff)
SlashCmdList.GOBLINGPT("link")
send("PLAYER_LOGIN")
assert(not strip.visible and not addon.linkEnabled)
SlashCmdList.GOBLINGPT("link on")
assert(strip.visible and addon.linkEnabled)
print("PASS toggle, status, persistence and bag updates while disabled")
local first=#frames
SlashCmdList.GOBLINGPT("link layout")
local editor=frames[first+1]
local function checkDefaults(layout)
    assert(layout[1].edge==1 and layout[1].pos==1 and layout[1].length==1)
    assert(layout[2].edge==4 and layout[2].pos==1 and layout[2].length==5)
    assert(layout[3].edge==3 and layout[3].pos==1 and layout[3].length==5)
end
checkDefaults(GoblinLedger.linkLayout)
frames[first+10]:OnClick()
assert(editor.visible)
frames[first+2]:OnClick()
frames[first+5]:OnClick()
send("PLAYER_LOGIN")
local layout=GoblinLedger.linkLayout
assert(layout[2].length==1 and layout[1].edge==2 and layout[2].pos==2)
assert(layout[3].edge==3 and layout[3].length==5)
assert(addon.marketClearance():find("bottom 6 pixels",1,true))
frames[first+7]:OnClick()
checkDefaults(layout)
frames[first+8]:OnClick()
assert(not editor.visible)
print("PASS independent layout buttons, reload and reset")
panel:Hide()
GoblinLedger.lastBlockedAction="ADDON_ACTION_FORBIDDEN SetPreferredGamepadInteractTarget() (link on)"
send("PLAYER_LOGIN")
clock=clock+901
send("AUCTION_HOUSE_SHOW")
assert(GoblinLedger.manualAHPanel and not panel.visible)
count=1600
scan()
assert(addon.scanning() and not panel.visible)
assert(scanWindow.visible and detail.text:find("Waiting"))
send("REPLICATE_ITEM_LIST_UPDATE")
assert(detail.text=="Reading listings: 50%  (800/1600)")
SlashCmdList.GOBLINGPT("status")
assert(not scanWindow.visible)
panel:Hide()
assert(scanWindow.visible)
timers[0]()
assert(detail.text:find("Scan complete") and not addon.scanning())
timers[5]()
assert(not scanWindow.visible)
clock=clock+901
scan()
send("AUCTION_HOUSE_CLOSED")
assert(scanWindow.visible and detail.text:find("cancelled"))
SlashCmdList.GOBLINGPT("sync")
assert(popups==0)
SlashCmdList.GOBLINGPT("status")
send("AUCTION_HOUSE_SHOW")
send("AUCTION_HOUSE_CLOSED")
assert(panel.visible)
frames[2]:OnEvent("ADDON_ACTION_FORBIDDEN","GoblinGPT","SetPreferredGamepadInteractTarget()")
assert(GoblinLedger.lastBlockedAction:find("AUCTION_HOUSE_CLOSED +0s panel shown",1,true))
Enum.TooltipDataType={Item=1}
TooltipDataProcessor={AddTooltipPostCall=noop}
local link,refreshes=nil,0
GameTooltip={IsShown=function() return true end,GetItem=function() return "Test",link end,
    RefreshData=function() refreshes=refreshes+1 end}
wipe=function(t) for k in pairs(t) do t[k]=nil end end
assert(loadfile("GoblinGPT/Crates.lua"))("",addon)
local crates=frames[#frames]
crates:OnEvent("AUCTION_HOUSE_CLOSED")
link="item:42"
crates:OnEvent("AUCTION_HOUSE_CLOSED")
assert(refreshes==0)
addon.bundles[42]={}
crates:OnEvent("AUCTION_HOUSE_CLOSED")
assert(refreshes==1)
print("PASS gamepad warning fallback, manual AH panel, and crate-only tooltip refresh")
