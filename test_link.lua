-- Produce physical RGB cell values using the real Lua encoder for --test --link.
local addon,cells,bar={},{},{}
local function noop() end
UIParent={GetHeight=function() return 768 end}
local width,height=2560,1440
function GetPhysicalScreenSize() return width,height end
local children={}
function CreateFrame(_,_,parent)
    if parent==UIParent then return setmetatable(bar,{__index=function() return noop end}) end
    assert(parent==bar)
    local child=setmetatable({cells={}},{__index=bar})
    children[#children+1]=child
    return child
end
function bar:SetPoint(anchor,parent,relative,x,y)
    assert(anchor=="TOPLEFT" and parent==UIParent and relative=="TOPLEFT")
    self.x,self.y=x or 0,-(y or 0)
    self.anchored=true
end
function bar:SetSize(w,h) self.width,self.height=w,h end
function bar:Hide() self.visible=false end
function bar:Show() self.visible=true end
function bar:SetScale(s) assert(math.abs(s*height-768)<0.001) end
function bar:SetScript(name,fn) self[name]=fn end
function bar:CreateTexture(_,layer)
    if layer=="BACKGROUND" then return {SetAllPoints=noop,SetColorTexture=noop} end
    local target=rawget(self,"cells") or cells
    local i=#target+1
    target[i]=0
    return {Show=noop,Hide=noop,SetSize=noop,ClearAllPoints=noop,SetPoint=function(_,_,_,_,x,y)
        local a,b=((i-1)%128)*3+384*math.floor((i-1)/256),math.floor((i-1)%256/128)*3
        if self.width==6 then a,b=b,a end
        assert(x==a and y==-b)
    end,SetColorTexture=function(_,r,g,b) target[i]=4*r+2*g+b end}
end
function UnitName() return "Demo" end
function GetRealmName() return "Booty Bay" end
function time() return os.time()+30 end
function GetMoney() return 10000000001 end
C_Item={GetItemNameByID=function(id) if id==2147483647 then return "Test Ore" end end}
assert(loadfile("GoblinGPT/Link.lua"))("",addon)
assert(bar.anchored and not bar.visible)
addon.setLinkEnabled(true)
assert(bar.visible)
local now=0
function GetTime() return now end
local inventoryPreset=inventoryPreset or 1
if inventoryPreset>1 then addon.linkLayout({{edge=1,pos=2,length=inventoryPreset}}) end
local file=assert(io.open(exportFile or arg[1],"wb"))
for k=1,2 do
    local t={ids={}}
    for bag=0,5 do
        addon.linkBag(t,k==1 and bag or bag-1,40)
        for i=1,40 do
            local item
            if i>1 then item={itemID=i==40 and 2147483647 or 248696,stackCount=i==40 and 70000 or 1,isBound=i==2} end
            addon.linkSlot(t,item)
        end
    end
    addon.linkUpdate(k,t)
end
local last,held=nil,0
for i=1,320 do
    now=now+.1
    bar:OnUpdate(.1)
    local frame=string.char(unpack(cells,1,bar.parts*256))
    if frame==last then held=held+1 end
    last=frame
    file:write(frame)
end
file:close()
assert(held>100, 'Strip never idled')

local probePath=barsFile or (arg and arg[2])
if probePath then
    assert(#children==0 and addon.testLink())
    local strips={bar,children[1],children[2]}
    for n=0,143 do
        local saved={}
        for i=1,2 do
            local code=math.floor(n/12^(i-1))%12
            saved[i]={edge=math.floor(code/3)+1,pos=code%3+1,length=1}
        end
        addon.linkLayout(saved)
        assert(bar.visible)
        assert(strips[3].x==0 and strips[3].width==width and strips[3].y==height-6)
        for i=1,2 do
            local f=strips[i]
            assert(f.y+f.height<=height-6)
            local e,p=saved[i].edge,saved[i].pos
            local v=e%2==0
            assert(f.width==(v and 6 or 384) and f.height==(v and 384 or 6))
            local d=({f.y,2560-f.x-6,1440-f.y-6,f.x})[e]
            assert(d==0 or d==6 or d==12)
            local a,last=v and f.y or f.x,(v and 1440 or 2560)-384
            local target=({0,last/2,last})[p]
            assert(a==target or (v and p~=2 and a==(p==1 and 18 or last-18)))
            for j=1,i-1 do
                local g=strips[j]
                assert(f.x>=g.x+g.width or g.x>=f.x+f.width or f.y>=g.y+g.height or g.y>=f.y+f.height)
            end
        end
    end
    addon.linkLayout({{},{},{edge=1,pos=1,length=1}})
    assert(bar.x==0 and bar.y==0 and bar.width==384 and children[2].y==height-6)
    assert(children[1].x==0 and children[1].y==18 and children[1].height==1152)
    print("PASS 144 independent edge layouts with reserved market rows")
    local probe=assert(io.open(probePath,"wb"))
    for i=1,300 do
        now=now+.099
        bar:OnUpdate(.099)
        assert(children[1].visible and children[2].visible)
        probe:write(string.char(unpack(cells,1,256)),string.char(unpack(children[1].cells,1,256)),
            string.char(unpack(children[2].cells,1,256)))
    end
    probe:close()
    now=now+1
    bar:OnUpdate(1)
    assert(bar.visible and not children[1].visible and not children[2].visible)
    width,height=3840,2160
    addon.linkLayout()
    assert(children[1].x==0 and children[1].y==18 and children[1].height==1920)
    local mixed={{edge=1,pos=1,length=1},{edge=2,pos=2,length=2},{edge=3,pos=1,length=5}}
    addon.linkLayout(mixed)
    assert(children[2].width==3840 and children[2].height==6 and children[2].parts==10)
    mixed[1].edge=3
    mixed[1].pos=3
    addon.linkLayout(mixed)
    assert(children[2].width==3840 and children[2].y==2154 and bar.y==2148)
    mixed[1].edge=1
    mixed[3].edge=4
    addon.linkLayout(mixed)
    assert(children[2].height==6 and children[2].width==3840)
    for _,size in ipairs({{1366,768},{1920,1080},{2560,1440},{3840,2160}}) do
        width,height=unpack(size)
        for preset=1,5 do
            for edge=1,4 do
                for pos=1,3 do
                    local saved={}
                    for i=1,3 do saved[i]={edge=edge,pos=pos,length=preset} end
                    addon.linkLayout(saved)
                    assert(bar.visible)
                    for i,f in ipairs(strips) do
                        assert(f.x>=0 and f.y>=0 and f.x+f.width<=width and f.y+f.height<=height)
                        assert(f.width==6 or f.height==6)
                        if i==3 then
                            assert(f.x==0 and f.y==height-6 and f.width==width and f.height==6)
                            assert(f.parts==math.min(16,math.floor(width/384)))
                        else
                            assert(f.width*f.height==f.parts*384*6)
                        end
                        for j=1,i-1 do
                            local g=strips[j]
                            assert(f.x>=g.x+g.width or g.x>=f.x+f.width or f.y>=g.y+g.height or g.y>=f.y+f.height)
                        end
                    end
                end
            end
        end
    end
    print("PASS edge presets, shared-space shortening and 4K layouts")
    addon.linkLayout({{edge=1,pos=1},{edge=2,pos=2},{edge=3,pos=1,length=5}})
    assert(addon.testLink() and #children==2)
    bar:OnUpdate(.1)
end
addon.setLinkEnabled(false)
assert(not addon.testLink())
for _,child in ipairs(children) do assert(not child.visible) end
bar:OnEvent("UI_SCALE_CHANGED")
assert(not bar.visible)
addon.setLinkEnabled(true)
bar:OnUpdate(.1)
assert(bar.visible and string.char(unpack(cells,1,256))==string.rep(string.char(0),256))
local ownedPath=ownedFile or (arg and arg[4])
if ownedPath then
    addon.linkLayout({{edge=1,pos=1},{edge=2,pos=2,length=1}})
    local t={ids={}}
    addon.linkBag(t,0,1)
    addon.linkSlot(t,nil)
    addon.linkUpdate(1,t)
    local rows={}
    for i=1,50 do rows[i]={4000000000+i,42,i,"listing",10000000001,1,0,1200} end
    rows[2]={2,43,2,"ah-unknown",nil,0,nil,nil}
    rows[3]={747038304,4603,10,"ah-sold",350,1,nil,3399}
    rows[7]={747038304,4603,1,"ah-sold",35,1,nil,3400}
    local function capture(path)
        local out=assert(io.open(path,"wb"))
        for i=1,120 do
            now=now+.1
            bar:OnUpdate(.1)
            if not children[1].visible then break end
            out:write(string.char(unpack(cells,1,256)),string.char(unpack(children[1].cells,1,256)))
        end
        out:close()
        assert(not children[1].visible)
    end
    addon.sendAuctions("Faction",rows)
    assert(addon.sendMarket("J|1|"..time().."|1|42,1,200,1|Faction"))
    capture(ownedPath)
    addon.stopMarket()
    assert(addon.replayAuctions("Unknown"):find("Faction"))
    capture(ownedPath..".replay")
    addon.sendAuctions("Faction",{})
    capture(ownedPath..".empty")
end
local marketFile=marketFile or (arg and arg[3])
if marketFile then
    width,height=3840,2160
    addon.linkLayout({{edge=1,pos=1},{edge=2,pos=2},{edge=3,pos=1,length=5}})
    local f=assert(io.open(marketFile..".txt","rb"))
    local journal=f:read("*a")
    f:close()
    local out=assert(io.open(marketFile..".bin","wb"))
    assert(addon.sendMarket(journal))
    addon.stopMarket()
    assert(addon.marketStatus()=="Market idle." and bar.visible)
    assert(addon.sendMarket(journal))
    local lastFrame
    for i=1,160000 do
        now=now+.1
        bar:OnUpdate(.1)
        if addon.marketStatus()=="Market idle." then break end
        if children[2] and children[2].visible then
            local parts={}
            for slot=0,children[2].parts-1 do
                parts[slot+1]=string.char(unpack(children[2].cells,slot*256+1,slot*256+256))
            end
            local bytes=table.concat(parts)
            if bytes~=lastFrame then out:write(bytes); lastFrame=bytes end
        end
    end
    out:close()
    assert(lastFrame and not children[2].visible and addon.marketStatus()=="Market idle.")
end
