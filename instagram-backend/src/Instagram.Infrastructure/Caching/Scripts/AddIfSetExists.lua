-- Guarded like the feed windows: never create the set (see IFamousFollowingWriter). Never touches the TTL.
-- Capped: ARGV[2] is the most accounts a set may hold (plus the "built" sentinel). A new account past it is
-- skipped; one already in the set is accepted again, so a replayed event stays idempotent.
if redis.call('EXISTS', KEYS[1]) == 0 then return false end
if redis.call('SISMEMBER', KEYS[1], ARGV[1]) == 0 and redis.call('SCARD', KEYS[1]) > tonumber(ARGV[2]) then
    return false
end
redis.call('SADD', KEYS[1], ARGV[1])
return 1
