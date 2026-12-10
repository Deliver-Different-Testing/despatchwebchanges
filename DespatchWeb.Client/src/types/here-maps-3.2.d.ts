// @types/heremaps tracks SDK 3.1; the app loads 3.2 (see utils/loadHereSdk.ts). Only the members the app
// uses that the 3.1 typings lack are declared here.
declare namespace H {
    namespace Map {
        enum EngineType {
            HARP = 3,
        }
    }

    namespace service {
        namespace Platform {
            interface DefaultLayersOptions {
                engineType?: H.Map.EngineType | undefined;
            }
        }
    }

    namespace mapevents {
        namespace Behavior {
            enum Feature {
                FRACTIONAL_ZOOM = 8,
            }
        }
    }

    namespace ui {
        namespace ZoomControl {
            interface Options {
                fractionalZoom?: boolean | undefined;
            }
        }
    }

    namespace map {
        interface Polyline {
            id?: string;
        }
    }
}
