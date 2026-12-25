# Redeem history from Twitch - work for later

Noted 2026-12-02. Not started, not designed.

## Wanted

Drop the mod's own redeem history and read it from Twitch instead, so the two are always in sync (decided by the user).

## Problem today (checked in code, not in-game)

- `TwitchCustomRewards.m_redeemHistory` is a list in memory. It is gone after leaving the world, also after a lost game connection.
- It doesn't see what happens on twitch.tv. When a redemption was already closed there, Twitch answers 404 and the history shows what the mod asked for ("Completed" or "Refunded"), which may be wrong. Chat no longer claims a refund in that case (`CustomRewardEvent.ClosedElsewhere`).

## Keep in mind

- `TwitchRedemptionClient.ListUnfulfilledAsync` already reads redemptions from Twitch, but per reward and only the unfulfilled ones.
- It only reaches rewards our app created.
- The rewards are deleted at logout. Not verified: whether Twitch still returns the redemptions of a deleted reward. Check this first.
- Test redeems (Trigger button, `WBTIUseRedeem`) don't exist on Twitch.
- Some state only exists in the mod: `IsUnknown`, `ResolveFailed`, `RejectReason`, and later the errors from `REDEEM_ERRORS_TODO.md`.
