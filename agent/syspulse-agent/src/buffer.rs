//! Bounded FIFO ring buffer preventing unbounded RAM growth during API outages.

use std::collections::VecDeque;

/// Fixed-capacity FIFO queue that drops the oldest item when full.
#[derive(Debug, Clone)]
pub struct RingBuffer<T> {
    items: VecDeque<T>,
    capacity: usize,
    dropped_total: u64,
}

impl<T> RingBuffer<T> {
    /// Creates a new ring buffer retaining at most `capacity` entries.
    ///
    /// A requested capacity of `0` is clamped to `1`.
    pub fn new(capacity: usize) -> Self {
        let cap = capacity.max(1);
        Self {
            items: VecDeque::with_capacity(cap),
            capacity: cap,
            dropped_total: 0,
        }
    }

    /// Pushes an entry to the back, evicting the oldest entry if already full.
    pub fn push(&mut self, item: T) {
        if self.items.len() == self.capacity {
            let _ = self.items.pop_front();
            self.dropped_total = self.dropped_total.saturating_add(1);
        }
        self.items.push_back(item);
    }

    /// Returns a reference to the oldest buffered item without removing it.
    pub fn peek(&self) -> Option<&T> {
        self.items.front()
    }

    /// Removes and returns the oldest buffered item.
    pub fn pop(&mut self) -> Option<T> {
        self.items.pop_front()
    }

    /// Returns the number of items currently retained.
    pub fn len(&self) -> usize {
        self.items.len()
    }

    /// Returns `true` if no items are buffered.
    pub fn is_empty(&self) -> bool {
        self.items.is_empty()
    }

    /// Returns the configured maximum capacity.
    pub fn capacity(&self) -> usize {
        self.capacity
    }

    /// Returns the total count of oldest entries evicted due to overflow.
    pub fn dropped_total(&self) -> u64 {
        self.dropped_total
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn evicts_oldest_on_overflow_and_drains_fifo() {
        let mut buf = RingBuffer::new(3);
        buf.push("s1");
        buf.push("s2");
        buf.push("s3");
        buf.push("s4");
        buf.push("s5");

        assert_eq!(buf.len(), 3);
        assert_eq!(buf.dropped_total(), 2);
        assert_eq!(buf.peek(), Some(&"s3"));
        assert_eq!(buf.pop(), Some("s3"));
        assert_eq!(buf.pop(), Some("s4"));
        assert_eq!(buf.pop(), Some("s5"));
        assert_eq!(buf.pop(), None);
        assert!(buf.is_empty());
    }
}
