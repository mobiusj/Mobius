param([int]$subtotal)
# Free shipping from 5000 cents, otherwise 600 cents.
if ($subtotal -gt 5000) { 0 } else { 600 }
