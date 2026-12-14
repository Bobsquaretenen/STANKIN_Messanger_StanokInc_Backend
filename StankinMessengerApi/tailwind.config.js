/** @type {import('tailwindcss').Config} */
module.exports = {
  content: ["./wwwroot/**/*.{html,js}"],
  theme: {
    extend: {
      colors: {
        primary: '#4a5a90',
        'primary-hover': '#3b4d96',
        'primary-dark': '#0f172a',
        'text-main': '#1f2937',
        'text-muted': '#6b7280',
        'sidebar-bg': 'rgba(255, 255, 255, 0.4)',
        'bg-body': '#f0f2f5',
        'bg-sidebar': '#ffffff',
        'bg-chat': '#f8f9fb',
        'header': '#e5e7eb',
        'msg-own': '#64748b',
        'msg-other': '#ffffff',
      },
      fontFamily: { 
        sans: ['Inter', 'system-ui', 'sans-serif'] 
      },
      borderRadius: { 
        'sm-base': '8px',
        'md-base': '12px',
        'lg-base': '18px',
        'field': '12px' 
      },
      boxShadow: {
        'app': '0 10px 15px -3px rgba(0,0,0,0.1), 0 4px 6px -2px rgba(0,0,0,0.05)',
        'bubble-other': '0 1px 2px rgba(1,1,1,0.5)',
        'btn': '0 4px 6px -1px rgba(74,90,144,0.3)',
      },
    },
  },
  plugins: [],
}