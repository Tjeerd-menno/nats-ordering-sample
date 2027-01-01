import { createTheme, Modal, type CSSVariablesResolver, type MantineColorsTuple } from '@mantine/core'

const pine: MantineColorsTuple = [
  '#edf6f2', '#d8eae2', '#b0d5c5', '#86c9aa', '#5fa98c', '#3f9275', '#2a7a5f', '#1f634c', '#194f3d', '#123a2d',
]
const brick: MantineColorsTuple = [
  '#fbefed', '#f5dad6', '#eab3ac', '#f08c82', '#d4665b', '#c04c41', '#b03c32', '#a2322a', '#842822', '#611c18',
]
// Neutrals lean slightly green so greys sit with the accent.
const gray: MantineColorsTuple = [
  '#f4f6f5', '#eaeeec', '#dce2df', '#ccd4d0', '#adb8b3', '#89968f', '#6a7871', '#4d5a54', '#333e39', '#17211d',
]
const dark: MantineColorsTuple = [
  '#e4eae6', '#c3ccc7', '#9aa8a1', '#74837c', '#3c4842', '#2e3833', '#222b27', '#1a211e', '#121715', '#0d1110',
]

// A DIN-style face from each platform, as on shipping labels and shelf tags.
const labelFont =
  "Bahnschrift, 'DIN Alternate', 'Franklin Gothic Medium', 'Nimbus Sans Narrow', 'Roboto Condensed', sans-serif"

export const theme = createTheme({
  primaryColor: 'pine',
  // Both shades carry white text at 4.5:1 or better.
  primaryShade: { light: 7, dark: 6 },
  colors: { pine, red: brick, gray, dark },
  black: '#17211d',
  defaultRadius: 3,
  cursorType: 'pointer',
  fontFamily: "'Segoe UI Variable Text', 'Segoe UI', system-ui, -apple-system, Roboto, sans-serif",
  fontFamilyMonospace: "'Cascadia Mono', ui-monospace, 'SF Mono', Menlo, Consolas, monospace",
  headings: {
    fontFamily: labelFont,
    fontWeight: '600',
    sizes: {
      h1: { fontSize: '2rem', lineHeight: '1.15' },
      h2: { fontSize: '1.25rem', lineHeight: '1.3' },
      h3: { fontSize: '1.0625rem', lineHeight: '1.35' },
    },
  },
  components: {
    Modal: Modal.extend({ styles: { title: { fontFamily: labelFont, fontSize: '1.25rem', fontWeight: 600 } } }),
  },
})

export const cssVariables: CSSVariablesResolver = () => ({
  variables: { '--shop-label-font': labelFont },
  light: {
    '--mantine-color-body': '#f4f6f5',
    '--mantine-color-dimmed': '#55625c',
    '--shop-surface': '#ffffff',
    '--shop-line': '#dce2df',
    '--shop-line-strong': '#17211d',
    '--shop-accent': '#1f634c',
    '--shop-accent-soft': '#e6f1ec',
    '--shop-pending': '#8a5600',
    '--shop-bad': '#a2322a',
    '--shop-track': '#ccd4d0',
  },
  dark: {
    '--mantine-color-body': '#121715',
    '--mantine-color-dimmed': '#9aa8a1',
    '--shop-surface': '#1a211e',
    '--shop-line': '#2e3833',
    '--shop-line-strong': '#74837c',
    '--shop-accent': '#86c9aa',
    '--shop-accent-soft': '#1d2c26',
    '--shop-pending': '#e2b35a',
    '--shop-bad': '#f08c82',
    '--shop-track': '#3c4842',
  },
})
