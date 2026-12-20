-- split_from_all.lua
-- 以 slime_all.aseprite 为唯一真源，按 tag 切出 6 个分动作源文件。
-- 用途：在总动画上手工改完 -> 跑这一条命令，子目录素材自动跟上。
--   "$A" -b --script "_scripts/split_from_all.lua"

local BASE = "E:\\Game create\\游戏工作台\\接入创作软件\\Aseprite\\生成素材\\一般怪物动作\\"
local SRC  = BASE .. "slime_all.aseprite"

local OUT = {
  { tag = "idle",         path = BASE .. "Idle\\slime_idle.aseprite" },
  { tag = "attack_lunge", path = BASE .. "Attack\\Lunge\\slime_attack_lunge.aseprite" },
  { tag = "hit",          path = BASE .. "Hit\\slime_hit.aseprite" },
  { tag = "jump",         path = BASE .. "Jump\\slime_jump.aseprite" },
  { tag = "fall",         path = BASE .. "Fall\\slime_fall.aseprite" },
  { tag = "dead",         path = BASE .. "Dead\\slime_dead.aseprite" },
}

local src = app.open(SRC)

local function frameNo(f)
  if type(f) == "number" then return f end
  return f.frameNumber
end

local function findTag(name)
  for _, t in ipairs(src.tags) do
    if t.name == name then return t end
  end
  return nil
end

local function findCel(layer, frame)
  for _, c in ipairs(src.cels) do
    if c.layer == layer and c.frameNumber == frame then return c end
  end
  return nil
end

local report = {}

for _, o in ipairs(OUT) do
  local tg = findTag(o.tag)
  if not tg then error("tag not found: " .. o.tag) end
  local f0, f1 = frameNo(tg.fromFrame), frameNo(tg.toFrame)
  local n = f1 - f0 + 1

  local dst = Sprite(src.width, src.height, ColorMode.RGB)

  -- 图层按从底到顶复制，名称/可见性/不透明度保持一致
  -- 注意：新 Sprite 自带一层空图层，第 1 层直接复用它，否则会多出一层 "Layer 1"
  for i, l in ipairs(src.layers) do
    local nl = dst.layers[1]
    if i > 1 then nl = dst:newLayer() end
    nl.name = l.name
    nl.opacity = l.opacity
    nl.blendMode = l.blendMode
    if not l.isVisible then nl.isVisible = false end
  end

  -- 先补足帧数，再往帧里塞 cel
  while #dst.frames < n do dst:newFrame() end

  for i = 1, n do
    local si = f0 + i - 1
    dst.frames[i].duration = src.frames[si].duration
    for li, l in ipairs(src.layers) do
      local c = findCel(l, si)
      if c then
        dst:newCel(dst.layers[li], i, Image(c.image), Point(c.position.x, c.position.y))
      end
    end
  end

  local nt = dst:newTag(1, n)
  nt.name = o.tag
  nt.aniDir = tg.aniDir

  dst:saveAs(o.path)
  table.insert(report, string.format("%-13s frames %d-%d -> %d 帧  %s", o.tag, f0, f1, n, o.path))
  pcall(function() dst:close() end)
end

print("=== split from slime_all.aseprite ===")
for _, line in ipairs(report) do print(line) end
