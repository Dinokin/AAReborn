if arg[1] then dofile(arg[1]) end

assert(select('#', math.randomseed(1)) == 0)
assert(math.random() == 18467 / 32768)
assert(math.random(3, 7) == 3 + math.floor(6334 / 32768 * 5))
assert(math.random(10) == 1 + math.floor(26500 / 32768 * 10))

print('AA2U module random fixture passed')
