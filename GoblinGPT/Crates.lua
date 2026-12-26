local _, addon = ...
-- Adapted from Crationeer. See Crationeer-LICENSE.txt.
if C_AddOns and C_AddOns.IsAddOnLoaded("Crationeer") then
    addon.crateLog = function() print("Crationeer is providing live quotes. Use /crationeerlog.") end
    return
end
local ah = C_AuctionHouse
local frame = CreateFrame("Frame")
local session, active
local queue, quotes = {}, {}

function addon.crateBusy() return session and (active or #queue>0) end
local history = {}
local function trace(message)
    if #history >= 80 then table.remove(history, 1) end
    history[#history + 1] = ("%.1fs %s"):format(GetTime() - session, message)
end

function addon.crateLog()
    print("GoblinGPT crates: " .. (session and "Current AH visit" or "Open the AH to record a lookup"))
    for _, entry in ipairs(history) do print(entry) end
end

local function describeKey(key)
    if type(key) ~= "table" then return tostring(key) end
    return ("%s (level %s, suffix %s)"):format(tostring(key.itemID), tostring(key.itemLevel), tostring(key.itemSuffix))
end

local function finish(label)
    trace(active.bundle[3] .. " -> " .. (type(label) == "table" and "Prices loaded" or label))
    quotes[active.bundle] = label
    active = nil
    if GameTooltip:IsShown() and GameTooltip.RefreshData then
        GameTooltip:RefreshData()
    end
end

local function quote(job, commodity)
    local id, need = job.bundle[1], job.bundle[2]
    if commodity then
        local tiers = {}
        for i = 1, ah.GetNumCommoditySearchResults(id) do
            local row = ah.GetCommoditySearchResultInfo(id, i)
            if not row then return "Price unavailable" end
            tiers[#tiers + 1] = row
        end
        table.sort(tiers, function(a, b) return a.unitPrice < b.unitPrice end)
        local best = { [0] = 0 }
        local count = 0
        for _, row in ipairs(tiers) do
            local available = math.min(need - count, row.quantity - (row.numOwnerItems or 0))
            for _ = 1, available do
                best[count+1] = best[count] + row.unitPrice
                count = count+1
            end
            if count == need then break end
        end
        return best
    else
        -- Descending iteration lets each whole auction contribute at most once.
        local best = { [0] = 0 }
        for i = 1, ah.GetNumItemSearchResults(job.key) do
            local row = ah.GetItemSearchResultInfo(job.key, i)
            if not row then return "Price unavailable" end
            if row.buyoutAmount and row.buyoutAmount > 0 and not row.containsAccountItem and not row.containsOwnerItem then
                for count = need - 1, 0, -1 do
                    if best[count] then
                        local nextCount = math.min(need, count + row.quantity)
                        best[nextCount] = math.min(best[nextCount] or math.huge, best[count] + row.buyoutAmount)
                    end
                end
            end
        end
        for count = need-1, 1, -1 do
            if best[count+1] then best[count] = math.min(best[count] or math.huge, best[count+1]) end
        end
        return best
    end
end

local nextSend = 0
frame:SetScript("OnUpdate", function()
    if not session then return end
    if addon.scanning() then
        if active then active.deadline = GetTime() + 20 end
        return
    end
    local now = GetTime()
    if not active then
        local bundle = table.remove(queue, 1)
        if not bundle then return end
        trace(("Looking up %s, item ID %d, need %d"):format(bundle[3], bundle[1], bundle[2]))
        active = { bundle = bundle, key = ah.MakeItemKey(bundle[1]), deadline = now + 20, request = "search" }
    end
    if now >= active.deadline then
        trace(active.request and ("Timed out waiting to send " .. active.request) or "Timed out waiting for matching AH results")
        finish("Price unavailable")
        return
    end
    if not active.request or now < nextSend or not ah.IsThrottledMessageSystemReady() then return end
    local request = active.request
    active.request = nil
    nextSend = now + 0.65
    trace("Sending " .. request .. " for " .. describeKey(active.key))
    active.deadline = now + 20
    if request == "search" then
        ah.SendSearchQuery(active.key, {}, true)
    elseif request == "commodity" then
        ah.RequestMoreCommoditySearchResults(active.bundle[1])
    else
        ah.RequestMoreItemSearchResults(active.key)
    end
end)

frame:SetScript("OnEvent", function(_, event, key)
    if event == "AUCTION_HOUSE_SHOW" then
        session = GetTime()
        trace("AH opened")
    elseif event == "AUCTION_HOUSE_CLOSED" then
        session, active = nil, nil
        wipe(history)
        wipe(queue)
        wipe(quotes)
        if GameTooltip:IsShown() and GameTooltip.RefreshData then GameTooltip:RefreshData() end
    elseif active then
        trace(event .. " key=" .. describeKey(key))
        if active.request == "search" or event == "AUCTION_HOUSE_THROTTLED_MESSAGE_DROPPED" then return end
        -- Browse searches also fire NEW_RESULTS_RECEIVED, with no item key.
        if not key then return end
        local commodity = type(key) == "number"
        local id = commodity and key or key.itemID
        if id ~= active.bundle[1] then return end
        if not commodity then
            if key.itemLevel ~= active.key.itemLevel or key.itemSuffix ~= active.key.itemSuffix then return end
            if event == "AUCTION_HOUSE_NEW_RESULTS_RECEIVED" then
                local info = ah.GetItemKeyInfo(key)
                if not info then trace("Item key details unavailable"); return end
                commodity = info.isCommodity
            end
        end
        if (commodity and ah.HasFullCommoditySearchResults(id)) or
            (not commodity and ah.HasFullItemSearchResults(key)) then
            local rows = commodity and ah.GetNumCommoditySearchResults(id) or ah.GetNumItemSearchResults(key)
            trace(("Full %s results: %d rows"):format(commodity and "commodity" or "item", rows))
            finish(quote(active, commodity))
        else
            active.request = commodity and "commodity" or "item"
            active.deadline = GetTime() + 20
        end
    end
end)
for _, event in ipairs({ "AUCTION_HOUSE_SHOW", "AUCTION_HOUSE_CLOSED", "AUCTION_HOUSE_NEW_RESULTS_RECEIVED", "ITEM_SEARCH_RESULTS_UPDATED",
    "ITEM_SEARCH_RESULTS_ADDED", "COMMODITY_SEARCH_RESULTS_UPDATED", "COMMODITY_SEARCH_RESULTS_ADDED",
    "COMMODITY_SEARCH_RESULTS_RECEIVED", "AUCTION_HOUSE_THROTTLED_MESSAGE_DROPPED" }) do
    frame:RegisterEvent(event)
end

TooltipDataProcessor.AddTooltipPostCall(Enum.TooltipDataType.Item, function(tip, data)
    if tip ~= GameTooltip or not addon.bundles[data.id] then return end
    local originalLines = tip:NumLines()
    local total, pending, unavailable = 0, false, false
    for _, bundle in ipairs(addon.bundles[data.id]) do
        if session and not quotes[bundle] then
            quotes[bundle] = "Checking..."
            queue[#queue + 1] = bundle
        end
        local requirement = bundle[2] .. " " .. bundle[3]
        local owned = C_Item.GetItemCount(bundle[1], false) or 0
        local missing = math.max(0, bundle[2] - owned)
        local label = missing == 0 and "Ready" or ("Need " .. missing)
        if session then
            local costs = quotes[bundle]
            local full = costs
            if type(costs) == "table" then
                full = costs[bundle[2]] and C_CurrencyInfo.GetCoinTextureString(costs[bundle[2]]) or "Low supply"
                if costs[missing] then total = total + costs[missing] else unavailable = true end
            elseif missing > 0 then
                if costs == "Checking..." then pending = true else unavailable = true end
            end
            label = label .. "  /  " .. full
        end
        local found = false
        for i = 2, originalLines do
            local line = _G["GameTooltipTextLeft" .. i]
            local text = line and line:GetText()
            if text and text:find(requirement, 1, true) then
                local price = _G["GameTooltipTextRight" .. i]
                if price and (not price:IsShown() or not price:GetText() or price:GetText() == "") then
                    price:SetText(label)
                    price:SetTextColor(1, 0.82, 0)
                    price:SetJustifyH("RIGHT")
                    price:Show()
                    found = true
                    break
                end
            end
        end
        if not found then tip:AddDoubleLine(requirement, label, 1, 1, 1, 1, 0.82, 0) end
    end
    if session then
        tip:AddLine("Row prices cover the full quantity.", 0.56, 0.89, 0.72)
        local result = unavailable and "Unavailable" or pending and "Checking..." or
            total == 0 and "Ready" or C_CurrencyInfo.GetCoinTextureString(total)
        tip:AddDoubleLine("Remaining cost", result, 1, 0.82, 0, 1, 0.82, 0)
    end
end)
