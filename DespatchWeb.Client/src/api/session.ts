export interface Session {
    contactId: number;
    firstName: string;
    fullName: string;
    dispatcher: string;
    timeZone: string;
    isNetworkPartner: boolean;
    isClientDriver: boolean;
    clientInternal: boolean;
    /** Granted dashboard keys, or null when the session is ungated. */
    visibleFeatures: string[] | null;
    /** undefined when the server did not say; callers pick their own fallback. */
    isUsCustomer: boolean | undefined;
    currencyCode: string;
    countryCode: string;
    npMapCenter: {lat: number; lng: number} | null;
    /** The tenant's own map centre (SignUpPageSettings), or null when it has none. */
    tenantMapCenter: {lat: number; lng: number} | null;
    /** The Book return role action: offers Return to sender. The server enforces it again. */
    canBookReturn: boolean;
}

/** Shape returned by GET /api/context. */
export interface SessionContextDto {
    contactId: number;
    staffId: number | null;
    firstName: string | null;
    fullName: string | null;
    email: string | null;
    dispatcher: string | null;
    timeZone: string | null;
    countryCode: string | null;
    isUsTenant: boolean;
    currencyCode: string;
    clientInternal: boolean;
    isNetworkPartner: boolean;
    isClientDriver?: boolean;
    visibleFeatures: string[] | null;
    npMapCenter: {lat: number; lng: number} | null;
    tenantMapCenter?: {lat: number; lng: number} | null;
    canBookReturn?: boolean;
    hubUrl: string | null;
}

let fetchedContext: SessionContextDto | null = null;
let session: Session | null = null;

export const setSessionContext = (context: SessionContextDto): void => {
    fetchedContext = context;
    session = null;
};

export const clearSessionContext = (): void => {
    fetchedContext = null;
    session = null;
};

const fromContext = (c: SessionContextDto): Session => ({
    contactId: c.contactId,
    firstName: c.firstName ?? '',
    fullName: c.fullName ?? '',
    dispatcher: c.dispatcher ?? '',
    timeZone: c.timeZone ?? '',
    isNetworkPartner: c.isNetworkPartner,
    isClientDriver: c.isClientDriver === true,
    clientInternal: c.clientInternal,
    visibleFeatures: c.visibleFeatures ?? null,
    isUsCustomer: c.isUsTenant,
    currencyCode: c.currencyCode,
    countryCode: c.countryCode ?? '',
    npMapCenter: c.npMapCenter ?? null,
    tenantMapCenter: c.tenantMapCenter ?? null,
    canBookReturn: c.canBookReturn === true,
});

const UNSET: Session = {
    contactId: 0,
    firstName: '',
    fullName: '',
    dispatcher: '',
    timeZone: '',
    isNetworkPartner: false,
    isClientDriver: false,
    clientInternal: false,
    visibleFeatures: null,
    isUsCustomer: undefined,
    currencyCode: '',
    countryCode: '',
    npMapCenter: null,
    tenantMapCenter: null,
    canBookReturn: false,
};

/**
 * The single reader of session data: the fetched /api/context store. Reads at call time so values
 * can be set after import, mapping once per context (it sits on per-cell formatting paths); before
 * it is set, returns inert defaults.
 */
export function getSession(): Session {
    if (!fetchedContext) return UNSET;
    return session ??= fromContext(fetchedContext);
}

export const getContactId = (): number => getSession().contactId;
export const getTimeZone = (): string => getSession().timeZone;
const isCountrySession = (code: string): boolean => getSession().countryCode.toUpperCase() === code;
export const isAuSession = (): boolean => isCountrySession('AU');
export const isNzSession = (): boolean => isCountrySession('NZ');
