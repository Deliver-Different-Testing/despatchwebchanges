/** The authored inline declaration. jsdom 31 resolves `var()` in computed styles, so `toHaveStyle` can no longer see the variable. */
export const inlineStyle = (element: Element | null, property: string): string =>
    (element as HTMLElement).style.getPropertyValue(property);
