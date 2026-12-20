-- =====================================================================
-- slime_actions.lua — 一般怪物「史莱姆」全套动作生成器  v3 / 32×32
--   Idle / Attack(Charge+Lunge) / Hit / Jump / Fall / Dead
--   朝右攻击，受击来自右侧（力从右向左推）
--   Unity 用：单帧 32×32，原地动作，位移交给引擎（根运动=0）
-- =====================================================================

local ROOT = [[E:\Game create\游戏工作台\接入创作软件\Aseprite\生成素材\一般怪物动作\]]

-- ---- 画布与造型（改这里可以整体缩放） -------------------------------
local W, H = 32, 32          -- Unity 资源规格
local BASE_Y = 27            -- 地面线（身体平底所在行）
local CX = 16                -- 身体中心 X
local RX0 = 10               -- 基础半宽（略宽于高 → 矮胖，静置的软体感）
local RY0 = 13               -- 基础半高
-- ---------------------------------------------------------------------

local pc = app.pixelColor
local C = {
  -- 场景无关的柔和配色：明暗跨度压到 5 阶（不是 6 阶高反差），
  -- 去掉纯白镜面，最高亮只到淡雾青，避免在暗场景里"自带打光"、
  -- 在亮场景里过曝。需要更强/更弱可在 Unity 里叠 SpriteRenderer.color。
  outline = pc.rgba(34, 48, 60, 255),
  dark    = pc.rgba(60, 150, 126, 255),
  shade   = pc.rgba(76, 170, 146, 255),
  body    = pc.rgba(94, 190, 164, 255),
  lit     = pc.rgba(116, 206, 180, 255),
  lit2    = pc.rgba(140, 220, 196, 255),
  hi      = pc.rgba(150, 224, 204, 255),
  gloss   = pc.rgba(178, 236, 220, 255),
  eye     = pc.rgba(16, 26, 38, 255),
  spark   = pc.rgba(236, 250, 246, 255),
  shadow  = pc.rgba(52, 104, 96, 255),
  goo     = pc.rgba(92, 192, 164, 255),
  gooRim  = pc.rgba(150, 224, 200, 255),
}

-- 三瓣偏移圆：{ 圆心x, 圆心y, 半径 }（归一化椭圆坐标，-1..1）
-- 亮部偏左上、暗部偏右下、深暗部更靠右下角。改这三个圆就能改光的方向和面积占比。
local LOBE_LIT  = { -0.47, -0.52, 0.54 }
local LOBE_SHADE = { 0.30,  0.34, 0.70 }
local LOBE_DARK = { 0.60,  0.66, 0.40 }
local P_SE = 2.00   -- 2.0 = 真椭圆；>2.05 起侧面会变成等宽直壁（柱子）

-- 眼睛不再全局统一：各动作按需要单独指定（受击侧闭眼、攻击顶部紧闭）
local UNIFY_EYES = false
local UNIFY_STYLE = "open"

-- ---------------------------------------------------------------- utils
local function put(img, x, y, c)
  if x >= 0 and y >= 0 and x < img.width and y < img.height then
    img:drawPixel(x, y, c)
  end
end

local function tint(v, a)
  local c = Color(v)
  return pc.rgba(c.red, c.green, c.blue, a)
end

-- 确定性伪随机（不依赖 math.random 实现）
local function lcg(seed)
  local s = seed % 2147483647
  if s <= 0 then s = s + 2147483646 end
  return function()
    s = (s * 16807) % 2147483647
    return (s - 1) / 2147483646
  end
end

local function make_frags(n, o)
  local rnd = lcg(o.seed or 7)
  local list = {}
  for i = 1, n do
    local ang
    if o.fulldir then
      ang = rnd() * math.pi * 2
    else
      ang = o.ang + (rnd() - 0.5) * o.spread
    end
    local sp = o.spmin + rnd() * (o.spmax - o.spmin)
    list[i] = {
      vx = math.cos(ang) * sp,
      vy = math.sin(ang) * sp,
      r = o.rmin + rnd() * (o.rmax - o.rmin),
      tone = rnd(),
      ox = (rnd() - 0.5) * o.jitter,
      oy = (rnd() - 0.5) * o.jitter,
    }
  end
  return list
end

local function circle(img, cx, cy, r, col)
  for yy = math.floor(cy - r - 1), math.ceil(cy + r + 1) do
    for xx = math.floor(cx - r - 1), math.ceil(cx + r + 1) do
      local ddx, ddy = xx - cx, yy - cy
      if ddx * ddx + ddy * ddy <= r * r then put(img, xx, yy, col) end
    end
  end
end

local function ring(img, cx, cy, r, col)
  local r2 = r + 1
  for yy = math.floor(cy - r2), math.ceil(cy + r2) do
    for xx = math.floor(cx - r2), math.ceil(cx + r2) do
      local ddx, ddy = xx - cx, yy - cy
      local d2 = ddx * ddx + ddy * ddy
      if d2 <= r2 * r2 and d2 > r * r then put(img, xx, yy, col) end
    end
  end
end

local function draw_frags(img, frags, f, o)
  local g = o.gravity or 1.1
  for _, p in ipairs(frags) do
    local x = o.x + p.ox + p.vx * f
    local y = o.y + p.oy + p.vy * f + 0.5 * g * f * f
    if o.groundY and y > o.groundY then y = o.groundY end
    local r = p.r * (1 - (o.shrink or 0.10) * f)
    if r > 0.28 then
      -- 碎片要比本体亮一档才读得出"崩下来的湿块"（本体压柔之后反差变小了）
      local base = C.lit
      if p.tone < 0.45 then base = C.hi
      elseif p.tone > 0.85 then base = C.body end
      local a = 255
      if o.fade then a = math.floor(255 * math.max(0, 1 - f / o.fade)) end
      if a > 12 then
        -- 只有够大的块才描边：半径 1.5 的块加 1px 描边会整个变成黑点
        if o.outline and r >= 2.0 then
          ring(img, x, y, r, tint(C.outline, a))
        end
        circle(img, x, y, r, tint(base, a))
        if r >= 1.6 then
          put(img, math.floor(x - r * 0.30), math.floor(y - r * 0.35), tint(C.lit, a))
        end
      end
    end
  end
end

-- ---------------------------------------------------------------- shadow
local function draw_shadow(img, s)
  local sq = s.sq or 1
  local lift = s.lift or 0
  local dx = s.dx or 0
  local rx = RX0 / math.sqrt(sq)
  local shrink = 1 / (1 + lift / 6)
  local srx = math.max(2.0, rx * 0.84 * shrink)
  local sry = math.max(1.4, 2.2 * shrink)
  local alpha = math.floor(84 * shrink)
  local gy = BASE_Y + 1
  local gx = CX + dx

  local function ell(cxx, cyy, arx, ary, a)
    for y = math.floor(cyy - ary), math.ceil(cyy + ary) do
      for x = math.floor(cxx - arx), math.ceil(cxx + arx) do
        local nx, ny = (x - cxx) / arx, (y - cyy) / ary
        if nx * nx + ny * ny <= 1.0 then
          put(img, x, y, tint(C.shadow, a))
        end
      end
    end
  end

  if s.shadow == "trail" then
    -- 坠落：影子只在水平方向被拉宽一点（下坠把投影拉扁），竖直方向的"拉扯感"交给身体
    -- 原因：身体离地仅 3~4px，任何竖向连接体都会和身体连成一根柱子
    ell(gx, gy, srx * (1.0 + 0.10 * lift), math.max(1.2, sry * 0.92), alpha)
  else
    ell(gx, gy, srx, sry, alpha)
  end
end

-- ---------------------------------------------------------------- eyes
-- 小尺寸（3px 眼）不做削角，否则会画成一个"十字"；直接实心块 + 1px 高光点
local function draw_eye(img, mask, ex, ey, w, h, style)
  local function pe(x, y, c)
    if mask[y] and mask[y][x] then put(img, x, y, c) end
  end

  local round = (w >= 4 and h >= 4)
  local lineY = ey + math.floor((h - 1) / 2)

  if style == "open" then
    for y = ey, ey + h - 1 do
      for x = ex, ex + w - 1 do
        local corner = round and (x == ex or x == ex + w - 1) and (y == ey or y == ey + h - 1)
        if not corner then pe(x, y, C.eye) end
      end
    end
    if w >= 4 and h >= 4 then
      pe(ex + 1, ey + 1, C.spark)
    elseif w >= 3 and h >= 3 then
      pe(ex + 1, ey, C.spark)
    end
  elseif style == "half" then
    -- 眯眼 = 2px 厚的横线（闭眼 = 1px 细线），3px 的眼睛也分得出来
    for y = lineY, ey + h - 1 do
      for x = ex, ex + w - 1 do pe(x, y, C.eye) end
    end
  elseif style == "closed" then
    for x = ex, ex + w - 1 do pe(x, lineY, C.eye) end
  elseif style == "x" then
    local n = math.min(w, h) - 1
    for i = 0, n do
      pe(ex + i, ey + i, C.eye)
      pe(ex + n - i, ey + i, C.eye)
    end
  end
end

-- ---------------------------------------------------------------- body
local function draw_body(img, s)
  local sq = s.sq or 1
  local rx = RX0 / math.sqrt(sq)
  local lift = s.lift or 0
  local dx = s.dx or 0
  local shear = s.shear or 0
  -- 贴地：椭圆被"身体底线"切平底（底座宽，像史莱姆不像球）
  -- 离地：用完整椭圆（底部圆润，像一坨被拉住的凝胶），并按比例缩小以保持总高度
  -- 关键：底线随 lift 上移，身体才真的离地（否则椭圆一直插在地里，跳不起来）
  local bodyY = BASE_Y - lift
  local ry, cy
  if lift > 0 then
    ry = RY0 * sq * 0.78   -- 0.78：离地仍用整圆，但缩得比 0.72 少，避免跳起来突然变小
    cy = bodyY - ry
  else
    ry = RY0 * sq
    cy = bodyY - ry * 0.58
  end
  local top = cy - ry
  local span = math.max(1, bodyY - top)
  local hgt = bodyY - top

  local function cx_at(y)
    local t = (bodyY - y) / span
    if t < 0 then t = 0 elseif t > 1 then t = 1 end
    return CX + dx + shear * t
  end

  local mask = {}
  for y = 0, H - 1 do
    mask[y] = {}
    for x = 0, W - 1 do
      -- 底部圆弧（ball arc）：越接近地面，侧面越往内收；
      -- 不做这一步的话，超椭圆被地面平切后会得到两侧直壁的"柱子"轮廓
      -- 底部圆角（fillet）：只在最下面 2~3 行轻轻内收。
      -- 静置的软体应当是"宽底盘"——接触面接近最大宽度，只有边缘倒一个小圆角；
      -- 收得太狠会变成水滴/锥形，违背软体摊在地上的力学直觉。
      -- 底边圆角：只倒最下面 1~2 行（避免刀刃般的直角），
      -- 接触面的宽度交给椭圆本身的曲率——越往下自然收窄，不会出现等宽直壁。
      local bw = 1.0
      local rb = 2.2
      local by = bodyY - y
      if by >= 0 and by < rb then
        local t = 1 - by / rb
        bw = 1 - 0.07 * (t * t)
      end
      local nx = (x - cx_at(y)) / (rx * bw)
      local ny = (y - cy) / ry
      local se = math.abs(nx) ^ P_SE + math.abs(ny) ^ P_SE
      if se <= 1.0 and y <= bodyY then
        mask[y][x] = true
        -- 贴轮廓的月牙着色（crescent shading）：
        --   亮 = 左上轮廓内侧的一道月牙；暗 = 右下轮廓内侧的一道月牙；
        --   中间是平坦的中调，中间用一条"明暗分界"过渡。
        -- 这样色阶边界跟着轮廓走，读作球体；若改用同心距离等值线，
        -- 在小尺寸上会变成几道斜条纹横切身体，像折叠而不是体积。
        -- 三瓣式柔和着色：用三个"偏移圆"划分亮部 / 暗部 / 深暗部。
        -- 圆偏向左上 → 亮部边界是凸向光的一侧弧线；偏移圆比"直线明暗分界"
        -- 更像球体，也比"同心等值线"少了横向条纹。
        local lit_d  = ((nx - LOBE_LIT[1]) / LOBE_LIT[3]) ^ 2 + ((ny - LOBE_LIT[2]) / LOBE_LIT[3]) ^ 2
        local sh_d   = ((nx - LOBE_SHADE[1]) / LOBE_SHADE[3]) ^ 2 + ((ny - LOBE_SHADE[2]) / LOBE_SHADE[3]) ^ 2
        local dark_d = ((nx - LOBE_DARK[1]) / LOBE_DARK[3]) ^ 2 + ((ny - LOBE_DARK[2]) / LOBE_DARK[3]) ^ 2
        local c
        if lit_d <= 1.0 then c = C.lit
        elseif dark_d <= 1.0 then c = C.dark
        elseif sh_d <= 1.0 then c = C.shade
        else c = C.body end
        put(img, x, y, c)
      end
    end
  end

  -- 描边：只在地面线以上、轮廓外扩 1px
  for y = 0, H - 1 do
    for x = 0, W - 1 do
      if not mask[y][x] and y < bodyY + 0.5 then
        local n = (mask[y - 1] and mask[y - 1][x]) or (mask[y + 1] and mask[y + 1][x])
                  or mask[y][x - 1] or mask[y][x + 1]
        if n then put(img, x, y, C.outline) end
      end
    end
  end

  -- 高光：按体高比例定位，适配各种挤压
  local function blob(bx, by, brx, bry, color)
    for y = math.floor(by - bry), math.ceil(by + bry) do
      for x = math.floor(bx - brx), math.ceil(bx + brx) do
        local nx, ny = (x - bx) / brx, (y - by) / bry
        if nx * nx + ny * ny <= 1.0 and mask[y] and mask[y][x] then
          put(img, x, y, color)
        end
      end
    end
  end

  -- 高光：沿光的来向、离边约 25% 处的一个 2px 柔点（凝胶的湿润反光）
  local hx = cx_at(top + hgt * 0.26) - rx * 0.42
  local hy = top + hgt * 0.26
  blob(hx, hy, math.max(1.2, rx * 0.10), math.max(1.0, hgt * 0.038), C.hi)

  -- 眼睛固定 3×3：如果让它跟着 rx/hgt 变（挤压时 3→4px），跨帧会"跳大小"
  local eyeW, eyeH = 3, 3
  local eyeY = math.floor(top + hgt * 0.42)
  local eyeDX = math.floor(rx * 0.36)
  local ecx = math.floor(cx_at(eyeY))
  local off = math.floor(eyeW / 2)
  draw_eye(img, mask, ecx - eyeDX - off, eyeY, eyeW, eyeH, s.eyesL or "open")
  draw_eye(img, mask, ecx + eyeDX - off, eyeY, eyeW, eyeH, s.eyesR or "open")
end

-- ---------------------------------------------------------------- fragments（按 32px 比例调过）
local hitFrags = make_frags(4, {
  seed = 31, ang = -0.65, spread = 1.3, spmin = 2.2, spmax = 4.2,
  rmin = 1.1, rmax = 1.8, jitter = 2,
})
local hitSpecks = make_frags(7, {
  seed = 57, ang = -0.55, spread = 2.0, spmin = 1.6, spmax = 5.0,
  rmin = 0.5, rmax = 0.85, jitter = 4,
})

local burstFrags = make_frags(8, {
  seed = 88, fulldir = true, spmin = 1.4, spmax = 3.0,
  rmin = 1.3, rmax = 2.2, jitter = 5,
})
local burstSmall = make_frags(9, {
  seed = 91, fulldir = true, spmin = 1.0, spmax = 3.0,
  rmin = 0.5, rmax = 0.9, jitter = 6,
})

-- ---------------------------------------------------------------- actions
-- dx 全部为 0 或极小值：位移交给引擎，帧内只做形变与倾角
local ACTIONS = {
  {
    dir = "Idle", file = "slime_idle", tag = "idle", dur = 0.17,
    frames = {
      -- 基准就是 Jump 第 1 帧的 sq=0.94（矮胖、宽底盘），四帧只在这个形态上呼吸
      { sq = 0.94 },
      { sq = 0.98 },
      { sq = 0.94 },
      { sq = 0.90 },
    },
  },
  {
    dir = "Attack\\Lunge", file = "slime_attack_lunge", tag = "attack_lunge", dur = 0.09,
    frames = {
      { sq = 1.06, shear = 4 },
      -- 顶部（腾空最高）两眼紧闭：用力感靠"身体拉满 + 眼睛全闭"一起给
      { sq = 1.12, lift = 3, shear = 3, eyesL = "closed", eyesR = "closed" },
      { sq = 1.02, lift = 3, shear = 2, eyesL = "closed", eyesR = "closed" },
      { sq = 0.82, shear = 0 },
    },
    shadowMode = "air",
  },
  {
    dir = "Hit", file = "slime_hit", tag = "hit", dur = 0.09,
    frames = {
      -- 受击来自右侧：右眼（受击侧）闭紧，左眼微微闭合（half = 2px 粗横线）
      { sq = 0.90, dx = -2, shear = -4, eyesL = "half", eyesR = "closed", fragF = 0.4 },
      { sq = 1.02, dx = -2, shear = -4, eyesL = "half", eyesR = "closed", fragF = 1.05 },
      { sq = 0.97, dx = -2, shear = -3, eyesL = "half", eyesR = "closed", fragF = 1.75 },
      { sq = 1.00, dx = -1, shear = -1, eyesL = "half", eyesR = "closed", fragF = 2.5 },
    },
    frag = {
      list = hitFrags, list2 = hitSpecks, x = CX + 9, y = BASE_Y - 14, gravity = 1.1,
      shrink = 0.10, fade = 4.5, outline = true,
    },
  },
  {
    dir = "Jump", file = "slime_jump", tag = "jump", dur = 0.11,
    frames = {
      -- 真实跳跃高度交给 Unity，帧内只做形变：不起跳太高，把画布空间让给拉伸/压扁
      { sq = 0.94 },
      { sq = 1.16, lift = 2 },
      { sq = 1.06, lift = 2 },
      { sq = 0.80 },
    },
    shadowMode = "air",
  },
  {
    dir = "Fall", file = "slime_fall", tag = "fall", dur = 0.10,
    frames = {
      { sq = 1.05, lift = 4.6, shadow = "trail" },
      { sq = 1.10, lift = 3.6, shadow = "trail" },
      { sq = 1.15, lift = 2.6, shadow = "trail" },
    },
  },
  {
    dir = "Dead", file = "slime_dead", tag = "dead", dur = 0.12,
    frames = {
      { sq = 1.00, eyesL = "x", eyesR = "x" },
      { sq = 1.08, eyesL = "x", eyesR = "x" },
      { hide = true, fragF = 0.9, puddle = 0.30 },
      { hide = true, fragF = 1.8, puddle = 0.72 },
      { hide = true, fragF = 2.8, puddle = 1.00 },
    },
    frag = {
      list = burstFrags, list2 = burstSmall,
      x = CX, y = BASE_Y - 8, gravity = 1.9, shrink = 0.09, outline = true, groundY = BASE_Y - 1,
    },
  },
}

-- ---------------------------------------------------------------- build
local function build_action(a)
  local path = ROOT .. a.dir .. "\\" .. a.file
  local n = #a.frames

  local spr = Sprite(W, H, ColorMode.RGB)
  local L_fx = spr.layers[1]
  L_fx.name = "shadow"
  local L_body = spr:newLayer()
  L_body.name = "body"

  while #spr.frames < n do spr:newFrame() end
  for i = 1, n do spr.frames[i].duration = a.dur end

  for i, s in ipairs(a.frames) do
    if s.shadow == nil and a.shadowMode then s.shadow = a.shadowMode end
    -- 统一眼睛：死亡保留叉眼，其余一律用 UNIFY_STYLE
    if UNIFY_EYES and a.tag ~= "dead" then
      s.eyesL, s.eyesR = UNIFY_STYLE, UNIFY_STYLE
    end

    local celS = spr:newCel(L_fx, i, Image(W, H, ColorMode.RGB), Point(0, 0))
    draw_shadow(celS.image, s)

    local celB = spr:newCel(L_body, i, Image(W, H, ColorMode.RGB), Point(0, 0))
    local img = celB.image

    if not s.hide then draw_body(img, s) end

    if s.puddle then
      local p = s.puddle
      local prx = 3 + 7 * p
      local pry = 1.0 + 1.5 * p
      local a1 = math.floor(225 * math.min(1, p + 0.3))
      local a2 = math.floor(190 * math.min(1, p + 0.25))
      for y = math.floor(BASE_Y - pry) - 1, math.ceil(BASE_Y + pry) + 1 do
        for x = math.floor(CX - prx) - 1, math.ceil(CX + prx) + 1 do
          local nx, ny = (x - CX) / prx, (y - (BASE_Y + 1)) / pry
          local d2 = nx * nx + ny * ny
          if d2 <= 1.0 then
            if d2 > 0.62 then put(img, x, y, tint(C.gooRim, a2))
            else put(img, x, y, tint(C.goo, a1)) end
          end
        end
      end
    end

    if a.frag and s.fragF then
      local o = a.frag
      draw_frags(img, o.list, s.fragF, o)
      if o.list2 then draw_frags(img, o.list2, s.fragF, o) end
    end
  end

  local tag = spr:newTag(1, n)
  tag.name = a.tag

  spr:saveAs(path .. ".aseprite")
  spr:saveCopyAs(path .. ".gif")
  print(string.format("OK %-22s %2d 帧  %s.aseprite", a.tag, n, a.file))
end

for _, a in ipairs(ACTIONS) do build_action(a) end
print("ALL DONE")
