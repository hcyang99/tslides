local output = assert(io.open(os.getenv("TSLIDES_TEX_OUTPUT") .. "/layout.jsonl", "w"))
local hlist, vlist, glyph, glue, kern, rule, disc = node.id("hlist"), node.id("vlist"),
  node.id("glyph"), node.id("glue"), node.id("kern"), node.id("rule"), node.id("disc")
local glue_types = node.subtypes("glue")
local boxattr, textattr, sourceattr, inlineattr =
  luatexbase.attributes.deckbox, luatexbase.attributes.decktext,
  luatexbase.attributes.decksource, luatexbase.attributes.deckinline
local slides = 0
local lineNumber = 0

local function integer(n) return math.floor(n + 0.5) end
local function record(kind, ...)
  local args = {...}
  local fields = {string.format('{"kind":"%s","data":[', kind)}
  for i, value in ipairs(args) do
    if i > 1 then fields[#fields + 1] = "," end
    if type(value) == "string" then
      -- Only basenames from the compiler-owned font paths enter this stream.
      fields[#fields + 1] = string.format("%q", value)
    else
      fields[#fields + 1] = tostring(integer(value))
    end
  end
  fields[#fields + 1] = "]}\n"
  output:write(table.concat(fields))
end

local function source_range(n)
  local first = node.has_attribute(n, sourceattr)
  local last = first
  if n.components then
    for c in node.traverse_id(glyph, n.components) do
      local a, b = source_range(c)
      if a then
        first = first and math.min(first, a) or a
        last = last and math.max(last, b) or b
      end
    end
  end
  return first, last
end

local function character(n, x, y, line, mathOwner)
  local first, last = source_range(n)
  local face = font.getfont(n.font)
  local ch = face.characters[n.char]
  local raw = face.shared and face.shared.rawdata
  local description = raw and raw.descriptions[n.char]
  local ink = description and description.boundingbox or {0, 0, 0, 0}
  local factor = face.size / (face.units_per_em or (raw and raw.metadata.units) or 1000)
  local ox, oy = x + n.xoffset, y - n.yoffset
  local file = (face.filename or ""):match("([^/\\]+)$") or ""
  record("glyph", line, first or 0, last or 0, ch and ch.index or 0, file, face.size,
    ox, oy, n.width, ox + ink[1] * factor, oy - ink[4] * factor,
    (ink[3] - ink[1]) * factor, (ink[4] - ink[2]) * factor, mathOwner or 0)
end

local horizontal, vertical

local function box(n, x, y, line, owner, mathOwner)
  local id = node.has_attribute(n, boxattr)
  local math = node.has_attribute(n, inlineattr)
  local text = node.has_attribute(n, textattr)
  if id then record("box", id, x, y - n.height, n.width, n.height + n.depth, y) end
  if math then
    record("inline", line or 0, math, x, y - n.height, n.width, n.height + n.depth, n.depth)
  end
  if n.id == hlist then
    horizontal(n.list, n, x, y, line, math or mathOwner)
  else
    vertical(n.list, n, x, y - n.height, line, text or owner, math or mathOwner)
  end
end

horizontal = function(head, parent, x, y, line, mathOwner)
  for n in node.traverse(head) do
    local kind = n.id
    if kind == hlist or kind == vlist then
      box(n, x, y + n.shift, line, nil, mathOwner)
      x = x + n.width
    elseif kind == glyph then
      if line then character(n, x, y, line, mathOwner) end
      x = x + n.width
    elseif kind == glue then
      local advance = node.effective_glue(n, parent)
      local subtype = glue_types[n.subtype]
      -- Alignment glue can inherit the first or last glyph's source attribute.
      if line and (subtype == "spaceskip" or subtype == "xspaceskip") then
        local source = node.has_attribute(n, sourceattr)
        if source then record("space", line, source, x, advance) end
      end
      x = x + advance
    elseif kind == kern then
      x = x + n.kern
    elseif kind == rule then
      x = x + n.width
    elseif kind == disc and n.replace then
      for g in node.traverse(n.replace) do
        if g.id == glyph then
          if line then character(g, x, y, line, mathOwner) end
          x = x + g.width
        elseif g.id == kern then x = x + g.kern end
      end
    end
  end
end

vertical = function(head, parent, x, y, line, owner, mathOwner)
  for n in node.traverse(head) do
    local kind = n.id
    if kind == hlist or kind == vlist then
      y = y + n.height
      local current = line
      if owner and kind == hlist and n.subtype == 1 then
        lineNumber = lineNumber + 1
        current = lineNumber
        record("line", owner, current, x + n.shift, y - n.height, n.width, n.height + n.depth, y)
      end
      box(n, x + n.shift, y, current, nil, mathOwner)
      y = y + n.depth
    elseif kind == glue then
      y = y + node.effective_glue(n, parent)
    elseif kind == kern then
      y = y + n.kern
    elseif kind == rule then
      y = y + n.height + n.depth
    end
  end
end

record("version", 1)
luatexbase.add_to_callback("pre_shipout_filter", function(page)
  slides = slides + 1
  local originX, originY = deck_origin_x, deck_origin_y
  record("page", slides, tex.pagewidth, tex.pageheight, originX, originY)
  box(page, originX, originY + page.height)
  return true
end, "tslides.measure")
luatexbase.add_to_callback("stop_run", function()
  record("end", slides)
  output:close()
end, "tslides.finish")
