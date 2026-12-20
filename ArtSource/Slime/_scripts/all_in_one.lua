-- =====================================================================
-- all_in_one.lua — 把 7 个动作合成到一个 .aseprite 里
--   产出一份 27 帧的源文件，每个动作一个 tag，Aseprite 里点 tag 即可分段预览
--   同时导出 slime_all.gif（全部帧连续播放 = 总预览）
-- =====================================================================

local ROOT = [[E:\Game create\游戏工作台\接入创作软件\Aseprite\生成素材\一般怪物动作\]]
local OUTNAME = "slime_all"

-- 顺序 = 帧顺序，也是总预览 GIF 的播放顺序
local ACTIONS = {
  { dir = "Idle",          file = "slime_idle",          tag = "idle" },
  { dir = "Attack\\Lunge",  file = "slime_attack_lunge",  tag = "attack_lunge" },
  { dir = "Hit",           file = "slime_hit",           tag = "hit" },
  { dir = "Jump",          file = "slime_jump",          tag = "jump" },
  { dir = "Fall",          file = "slime_fall",          tag = "fall" },
  { dir = "Dead",          file = "slime_dead",          tag = "dead" },
}

local W, H = 32, 32
local LAYERS = { "shadow", "body" }   -- 与单个动作文件的图层顺序保持一致

-- ---------------------------------------------------------------- setup
local spr = Sprite(W, H, ColorMode.RGB)
local layerMap = {}
spr.layers[1].name = LAYERS[1]
layerMap[LAYERS[1]] = spr.layers[1]
for i = 2, #LAYERS do
  local l = spr:newLayer()
  l.name = LAYERS[i]
  layerMap[LAYERS[i]] = l
end

local function ensure_frame(idx)
  while #spr.frames < idx do spr:newFrame() end
end

-- 从源 sprite 里按 图层名 + 帧号 找 cel（spr:cel 不存在，只能遍历）
local function find_cel(src, layerName, frameNo)
  for _, c in ipairs(src.cels) do
    if c.layer and c.layer.name == layerName and c.frame.frameNumber == frameNo then
      return c
    end
  end
  return nil
end

-- ---------------------------------------------------------------- merge
local total = 0
local ranges = {}

for _, a in ipairs(ACTIONS) do
  local path = ROOT .. a.dir .. "\\" .. a.file .. ".aseprite"
  local src = app.open(path)
  if not src then
    print("ERROR: cannot open " .. path)
    return
  end

  local from = total + 1
  for f = 1, #src.frames do
    total = total + 1
    ensure_frame(total)
    spr.frames[total].duration = src.frames[f].duration

    for _, lname in ipairs(LAYERS) do
      local scel = find_cel(src, lname, f)
      -- 每帧都建 cel：源里某些帧可能没有该图层内容，建空 cel 保持图层结构整齐
      local cel = spr:newCel(layerMap[lname], total, Image(W, H, ColorMode.RGB), Point(0, 0))
      if scel and scel.image then
        cel.image:drawImage(scel.image, 0, 0)
      end
    end
  end

  local to = total
  ranges[#ranges + 1] = { tag = a.tag, from = from, to = to }
  src:close()
end

-- 去掉默认就有的第 1 帧的反向重复（Sprite() 自带 1 帧，已被上面复用）
for _, r in ipairs(ranges) do
  local t = spr:newTag(r.from, r.to)
  t.name = r.tag
end

spr:saveAs(ROOT .. OUTNAME .. ".aseprite")
spr:saveCopyAs(ROOT .. OUTNAME .. ".gif")

local names = {}
for _, r in ipairs(ranges) do
  names[#names + 1] = string.format("%-14s %2d..%-2d (%d 帧)", r.tag, r.from, r.to, r.to - r.from + 1)
end
print("ALL-IN-ONE  " .. total .. " 帧 / " .. #ranges .. " 个 tag")
print(table.concat(names, "\n"))
print("-> " .. OUTNAME .. ".aseprite  +  " .. OUTNAME .. ".gif")
