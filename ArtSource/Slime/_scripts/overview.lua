-- 把各个动作按行拼成一张总览图（供快速查看全部动作）
local ROOT = [[E:\Game create\游戏工作台\接入创作软件\Aseprite\生成素材\一般怪物动作\]]
local OUT = ROOT .. "_overview5x.png"
local BG = { 176, 170, 196 }   -- 中灰紫底：半透明阴影才看得见

local FILES = {
  "Idle\\slime_idle.aseprite",
  "Attack\\Lunge\\slime_attack_lunge.aseprite",
  "Hit\\slime_hit.aseprite",
  "Jump\\slime_jump.aseprite",
  "Fall\\slime_fall.aseprite",
  "Dead\\slime_dead.aseprite",
}

local function blend(dst, x, y, v)
  local s = Color(v)
  local sa = s.alpha / 255
  if sa <= 0 then return end
  if sa >= 1 then dst:drawPixel(x, y, v) return end
  local d = Color(dst:getPixel(x, y))
  local da = d.alpha / 255
  local oa = sa + da * (1 - sa)
  if oa <= 0 then return end
  local function ch(sc, dc)
    return math.max(0, math.min(255, math.floor((sc * sa + dc * da * (1 - sa)) / oa + 0.5)))
  end
  dst:drawPixel(x, y, app.pixelColor.rgba(
    ch(s.red, d.red), ch(s.green, d.green), ch(s.blue, d.blue),
    math.floor(oa * 255 + 0.5)))
end

local sprites = {}
local maxFrames, cellW, cellH = 0, 0, 0
for _, f in ipairs(FILES) do
  local spr = app.open(ROOT .. f)
  sprites[#sprites + 1] = spr
  if #spr.frames > maxFrames then maxFrames = #spr.frames end
  if spr.width > cellW then cellW = spr.width end
  if spr.height > cellH then cellH = spr.height end
end

local W, H = cellW * maxFrames, cellH * #sprites
local sheet = Image(W, H, ColorMode.RGB)
local bgc = app.pixelColor.rgba(BG[1], BG[2], BG[3], 255)
for y = 0, H - 1 do for x = 0, W - 1 do sheet:drawPixel(x, y, bgc) end end

for row, spr in ipairs(sprites) do
  for fi = 1, #spr.frames do
    local ox, oy = (fi - 1) * cellW, (row - 1) * cellH
    for _, lay in ipairs(spr.layers) do
      if lay.isVisible then
        for _, c in ipairs(spr.cels) do
          if c.layer == lay and c.frame.frameNumber == fi and c.image then
            for y = 0, c.image.height - 1 do
              for x = 0, c.image.width - 1 do
                blend(sheet, ox + x + c.position.x, oy + y + c.position.y, c.image:getPixel(x, y))
              end
            end
          end
        end
      end
    end
  end
end

local k = 5
local big = Image(W * k, H * k, ColorMode.RGB)
for y = 0, H * k - 1 do
  local sy = math.floor(y / k)
  for x = 0, W * k - 1 do
    big:drawPixel(x, y, sheet:getPixel(math.floor(x / k), sy))
  end
end

local tmp = Sprite(big.width, big.height, ColorMode.RGB)
tmp:newCel(tmp.layers[1], 1, big, Point(0, 0))
tmp:saveCopyAs(OUT)
print(string.format("overview %dx%d -> %s", big.width, big.height, OUT))
