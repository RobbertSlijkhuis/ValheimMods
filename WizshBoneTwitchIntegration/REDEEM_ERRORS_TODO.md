# Redeem errors - work for later

Noted 2026-12-02. Not started, not designed.

## Wanted

A UI element that shows redeem errors and what went wrong, so the user can decide what to do with the redemption (decided by the user, instead of refunding automatically).

## Problem today (checked in code, not in-game)

- `TwitchCustomRewards.HandleRedeem` only catches `RedeemException`. Any other exception from an effect goes to `Update()`, which only logs it.
- The redemption stays unfulfilled in the redeem history, with Complete and Refund buttons, but nothing shows that it failed or why.
- With auto-resolve on, `IsWaiting` doesn't count it, so the logout warning doesn't mention it either.

## Keep in mind

- Delayed effects (surprise chest, detonate, flashbang) run after `HandleRedeem` is done, so their errors need to be caught separately. Done for detonate and flashbang (2026-12-31): `RedeemQueue` catches them, refunds the redeem when the effect had not started yet and only logs the error when it had.
- An effect can fail halfway, so part of it may already have happened.
