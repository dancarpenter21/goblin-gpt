-- Run from the project root in Lua 5.1. No WoW client or user files.
local addon={bundles={}}
local frames={}
local function noop() end
function CreateFrame()
    local f=setmetatable({},{__index=function() return noop end})
    function f:Show() self.visible=true end
    function f:Hide() self.visible=false end
    function f:SetEnabled(v) self.enabled=v end
    function f:CreateTexture() return self end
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
    local original=obj[key]
    obj[key]=function() original(); fn() end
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
assert(loadfile("GoblinGPT/Economy.lua"))("",addon)
assert(loadfile("GoblinGPT/GoblinGPT.lua"))("",addon)
assert(loadfile("GoblinGPT/Crates.lua"))
local function send(e)
    frames[1]:OnEvent(e)
    frames[2]:OnEvent(e)
end
send("PLAYER_LOGIN")
send("AUCTION_HOUSE_SHOW")
local panel,button=frames[3],frames[5]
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
assert(#GoblinLedger.batch==2 and popups==2)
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
if exportFile then
    local f=assert(io.open(exportFile,"w"))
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
print("PASS equipped gear, unequip and recipe context")
