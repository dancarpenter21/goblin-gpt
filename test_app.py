import time
import unittest
from pathlib import Path
from lupa.lua51 import LuaRuntime
from app import DEMO, Ledger


class Tests(unittest.TestCase):
    def setUp(self):
        self.text=DEMO.replace('NOW',str(int(time.time())))
        self.l=Ledger(self.text)

    def test_chain(self):
        p=self.l.plan('Firefin Snappers')
        for match in ['+4g 2s 50c','Sell 15 × Fire Oil','Craft 5 × Oil of Immolation']:
            self.assertIn(match,p)

    def test_whole_stack(self):
        for budget in [0,2499]:
            p=self.l.plan('all',budget)
            self.assertIn('+1g 90s 0c',p)
            self.assertNotIn('Buy ',p)

    def test_incomplete(self):
        for s in [self.text[:-1],self.text.replace('|4"', '|5"')]:
            with self.assertRaises(ValueError):
                Ledger(s)

    def test_prices(self):
        self.l.price[6359]=90000
        self.assertIn('No priced craft',self.l.plan())
        del self.l.price[6359]
        self.assertIn('No buyout',self.l.plan('6359'))

    def test_loop(self):
        self.l.recipes[3]=(6359,100,{6371:1})
        self.assertIn('+4g 2s 50c',self.l.plan())

    def test_lua(self):
        runtime=LuaRuntime()
        runtime.execute("""
        local function noop() end
        function CreateFrame()
            local frame=setmetatable({}, {__index=function() return noop end})
            function frame:CreateTexture() return self end
            function frame:CreateFontString() return self end
            function frame:SetScript(name,f) if name=="OnEvent" then event=f end end
            return frame
        end
        addon={bundles={},startLedger=noop,observe=noop,record=noop}
        date=os.date
        StaticPopup_Hide=noop
        C_Map={GetBestMapForUnit=function() return 1453 end}
        function UnitName() return "Test" end
        function GetRealmName() return "Booty Bay" end
        function GetMoney() return 5 end
        time=os.time
        StaticPopupDialogs={}
        function StaticPopup_Show(k,n) count=n end
        SlashCmdList={}
        NUM_BAG_SLOTS=0
        C_Container={GetContainerNumSlots=function() return 1 end,
            GetContainerItemInfo=function() return {itemID=6359,stackCount=40} end}
        C_Item={GetItemNameByID=function() return "Firefin Snapper" end}
        C_Timer={After=function(t,f) if t<1 then f() end end}
        C_TradeSkillUI={GetAllRecipeIDs=function() return {123} end,
            GetRecipeInfo=function() return {learned=true} end,
            GetRecipeSchematic=function() return {outputItemID=6371,quantityMin=1,
            reagentSlotSchematics={{required=true,quantityRequired=2,reagents={{itemID=6359}}}}} end}
        C_AuctionHouse={ReplicateItems=function() end,GetNumReplicateItems=function() return 801 end,
            GetReplicateItemInfo=function() return "Fish",0,40,0,0,0,0,0,0,40000,0,0,0,0,0,0,6359 end}
        """)
        runtime.execute(Path('GoblinGPT/GoblinGPT.lua').read_text(encoding='utf8'), 'GoblinGPT', runtime.globals().addon)
        runtime.execute("""
        event(nil,'PLAYER_LOGIN')
        event(nil,'TRADE_SKILL_SHOW')
        event(nil,'AUCTION_HOUSE_SHOW')
        assert(not addon.scanning())
        SlashCmdList.GOBLINGPT('scan')
        event(nil,'REPLICATE_ITEM_LIST_UPDATE')
        assert(count==801 and GoblinLedger.market[801]=='A|6359|40|40000')
        assert(GoblinLedger.recipes[123]=='R|123|6371|1|6359|2')
        assert(GoblinLedger.bags[1]=='B|6359|40')
        """)


if __name__=='__main__':
    unittest.main()

