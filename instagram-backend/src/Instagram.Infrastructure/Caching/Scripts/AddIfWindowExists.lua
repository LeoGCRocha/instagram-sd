-- One atomic step per window: skip when the window does not exist (reply nil), otherwise add the photo and keep
-- only the newest N (trim by rank drops the lowest scores, which are the oldest photos). The write never
-- touches the key's TTL, so writes cannot keep an inactive user's feed alive.
if redis.call('EXISTS', KEYS[1]) == 0 then return false end
redis.call('ZADD', KEYS[1], ARGV[1], ARGV[2])
redis.call('ZREMRANGEBYRANK', KEYS[1], 0, -(tonumber(ARGV[3]) + 1))
return 1
