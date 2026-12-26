-- Run from the project root in Lua 5.1. No WoW client or user files.
local addon={bundles={}}
local frames={}
local function noop() end
function CreateFrame()
    local f=setmetatable({},{__index=function() return noop end})
    function f:CreateTexture() return self end
    function f:CreateFontString() return self end
    function f:SetScript(name,fn) self[name]=fn end
    frames[#frames+1]=f
    return f
end
local start=os.time()-2000
local clock=start
function time() return clock end
date=os.date
function UnitName() return "Test" end
function GetRealmName() return "Test Realm" end
function GetMoney() return 20000 end
C_Item={GetItemNameByID=function() return "Ore" end}
C_Container={GetContainerNumSlots=function() return 1 end,GetContainerItemInfo=noop}
NUM_BAG_SLOTS=0
local ticker,requests,popups=nil,0,0
C_Timer={NewTicker=function(_,fn) ticker=fn end,After=noop}
SlashCmdList={}
StaticPopupDialogs={}
function StaticPopup_Show() popups=popups+1 end
local count=2
C_AuctionHouse={
    ReplicateItems=function() requests=requests+1 end,
    GetNumReplicateItems=function() return count end,
    GetReplicateItemInfo=function() return "Ore",nil,5,nil,nil,nil,nil,nil,nil,1000,nil,nil,nil,nil,nil,nil,42 end
}
assert(loadfile("GoblinGPT/Economy.lua"))("",addon)
assert(loadfile("GoblinGPT/GoblinGPT.lua"))("",addon)
assert(loadfile("GoblinGPT/Crates.lua"))
local function send(e)
    frames[1]:OnEvent(e)
    frames[2]:OnEvent(e)
end
send("PLAYER_LOGIN")
send("AUCTION_HOUSE_SHOW")
ticker()
ticker()
assert(requests==1)
send("REPLICATE_ITEM_LIST_UPDATE")
assert(GoblinLedger.batch[1]=="J|1|"..start.."|2|42,5,1000,2")
ticker()
assert(requests==1)
clock=clock+901
ticker()
send("REPLICATE_ITEM_LIST_UPDATE")
assert(#GoblinLedger.batch==2 and popups==0)
clock=clock+901
ticker()
send("AUCTION_HOUSE_CLOSED")
send("REPLICATE_ITEM_LIST_UPDATE")
assert(#GoblinLedger.batch==2)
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
send("AUCTION_HOUSE_SHOW")
count=0
ticker()
send("REPLICATE_ITEM_LIST_UPDATE")
assert(#GoblinLedger.market==2 and #GoblinLedger.batch==0)
for _,v in ipairs(GoblinLedger.events) do
    local _,pipes=v:gsub("|","")
    assert(pipes==7,v)
end
print("PASS recipe, yield, vendor context and empty scan protection")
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
