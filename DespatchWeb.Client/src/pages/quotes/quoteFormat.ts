import {dayjs, formatLongDateTime, getIanaTimezone} from '../../utils/dateUtils';
import type {QuoteAddressCheck, QuoteRow, QuoteState} from '../../types/quotes';

export const instantInTenantTime = (iso: string | null): string =>
    iso ? formatLongDateTime(dayjs(iso).tz(getIanaTimezone())) : '';

export const STATE_COLOUR: Record<QuoteState, string> = {
    Open: 'blue',
    Expired: 'orange',
    Voided: 'gray',
    Accepted: 'green',
};

export const canAccept = (quote: Pick<QuoteRow, 'state'>): boolean => quote.state === 'Open';

export const canVoid = (quote: Pick<QuoteRow, 'state'>): boolean => quote.state === 'Open';

export const canSend = (quote: Pick<QuoteRow, 'state'>): boolean => quote.state === 'Open';

export const splitAddresses = (value: string): string[] => value.split(/[,;\s]+/).filter(Boolean);

export const addressCheckMessage = (check: Pick<QuoteAddressCheck, 'outcome' | 'pickupMiles' | 'deliveryMiles' | 'toleranceMiles'>): string => {
    const far = [['pickup', check.pickupMiles], ['delivery', check.deliveryMiles]]
        .filter(([, miles]) => miles != null && (miles as number) > check.toleranceMiles)
        .map(([stop, miles]) => `${stop} ${miles} mi`)
        .join(', ');
    if (check.outcome === 'PriceStands') return `The address is within ${check.toleranceMiles} miles of the ZIP centre, so the quoted price stands.`;
    if (check.outcome === 'Repriced') return 'The address is confirmed at the new price.';
    return `The address is further than ${check.toleranceMiles} miles from the ZIP centre (${far}). Re-price the job, then confirm here.`;
};

export const canUnvoid = (quote: Pick<QuoteRow, 'state'>): boolean => quote.state === 'Voided' || quote.state === 'Expired';

export const sentLabel = (quote: Pick<QuoteRow, 'sentUtc' | 'sentTo'>): string =>
    quote.sentUtc ? `Sent ${instantInTenantTime(quote.sentUtc)}${quote.sentTo ? ` to ${quote.sentTo}` : ''}` : 'Not sent';

export const priceChanged = (quote: Pick<QuoteRow, 'quotedAmount' | 'currentAmount'>): boolean =>
    quote.currentAmount != null && Math.abs(quote.currentAmount - quote.quotedAmount) >= 0.01;
