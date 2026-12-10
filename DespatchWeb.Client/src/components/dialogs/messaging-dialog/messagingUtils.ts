
import {type ConversationKey, type MessageContactOption, type RecentConversation} from './types';
import {dayjs, parseDateFromApi} from '../../../utils/dateUtils';

export const MESSAGE_BODY_STYLE = {whiteSpace: 'pre-wrap', wordBreak: 'break-word'} as const;
export const EMPTY_GLYPH_SIZE = 48;

export const conversationCount = (n: number) => `${n} conversation${n === 1 ? '' : 's'}`;

export const conversationKey = (conv: ConversationKey) => `${conv.otherPartyType}-${conv.otherPartyId}`;

export function normalizeContact(contact: MessageContactOption | RecentConversation): MessageContactOption {
    if ('otherPartyId' in contact) {
        return {
            id: `${contact.otherPartyId}-${contact.otherPartyType}`,
            recordId: contact.otherPartyId,
            name: contact.otherPartyName,
            otherMessagePartyType: contact.otherPartyType,
            status: contact.otherPartyStatus || 'unknown',
        };
    }
    return contact;
}

export function generateInitials(name: string): string {
    if (!name) return '??';
    const parts = name.split(' ').filter(p => p.length > 0);
    const first = parts[0];
    const last = parts[parts.length - 1];
    if (first === undefined || last === undefined) return '??';
    if (parts.length === 1) return first.substring(0, 2).toUpperCase();
    return `${first[0] ?? ''}${last[0] ?? ''}`.toUpperCase();
}

/** A Mantine palette key — Indicator takes it directly, the dot builds a var from it. */
export function getStatusColor(status: string): string {
    const normalizedStatus = status?.toLowerCase() || '';
    if (normalizedStatus === 'online' || normalizedStatus === 'active') return 'green';
    if (normalizedStatus === 'away' || normalizedStatus === 'busy') return 'yellow';
    return 'gray';
}

export function formatMessageTime(messageTime: string): string {
    const time = parseDateFromApi(messageTime);
    const now = dayjs();
    const diffInMinutes = now.diff(time, 'minute');
    const diffInHours = now.diff(time, 'hour');

    if (diffInMinutes < 1) return 'Just now';
    if (diffInMinutes < 60) return `${diffInMinutes}m ago`;
    if (diffInHours < 24) return time.format('HH:mm');
    if (diffInHours < 48) return `Yesterday ${time.format('HH:mm')}`;
    return time.format('MMM D, HH:mm');
}

export function formatLastMessageTime(lastMessageTime: string): string {
    if (!lastMessageTime) return '';
    const time = parseDateFromApi(lastMessageTime);
    const now = dayjs();
    const diffInMinutes = now.diff(time, 'minute');
    const diffInHours = now.diff(time, 'hour');
    const diffInDays = now.diff(time, 'day');

    if (diffInMinutes < 1) return 'Now';
    if (diffInMinutes < 60) return `${diffInMinutes}m`;
    if (diffInHours < 24) return time.format('HH:mm');
    if (diffInDays < 7) return time.format('ddd');
    return time.format('MMM D');
}

export function formatDateSeparator(messageTime: string): string {
    const time = parseDateFromApi(messageTime);
    const now = dayjs();
    if (time.isSame(now, 'day')) return 'Today';
    if (time.isSame(now.subtract(1, 'day'), 'day')) return 'Yesterday';
    if (now.diff(time, 'day') < 7) return time.format('dddd');
    if (time.isSame(now, 'year')) return time.format('MMM D');
    return time.format('MMM D, YYYY');
}

export function isSameDay(time1: string, time2: string): boolean {
    const date1 = parseDateFromApi(time1);
    const date2 = parseDateFromApi(time2);
    return date1.isSame(date2, 'day');
}

// How close to the bottom (in px) still counts as "following" the thread.
export const NEAR_BOTTOM_THRESHOLD_PX = 80;

export function isNearBottom(
    el: Pick<HTMLElement, 'scrollHeight' | 'scrollTop' | 'clientHeight'>,
    threshold = NEAR_BOTTOM_THRESHOLD_PX,
): boolean {
    return el.scrollHeight - el.scrollTop - el.clientHeight < threshold;
}

// Consecutive messages from the same party within this window are grouped
// into a single visual run (shared timestamp, tighter spacing).
export const MESSAGE_GROUP_WINDOW_MINUTES = 5;

export function withinGroupingWindow(earlier: string, later: string): boolean {
    const a = parseDateFromApi(earlier);
    const b = parseDateFromApi(later);
    return Math.abs(b.diff(a, 'minute')) <= MESSAGE_GROUP_WINDOW_MINUTES;
}
