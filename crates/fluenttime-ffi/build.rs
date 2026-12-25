fn main() {
    println!("cargo:rerun-if-changed=src/ffi.rs");
    let out_dir = std::path::Path::new("../../src/FluentTime.App/Interop");
    let _ = std::fs::create_dir_all(out_dir);
    csbindgen::Builder::default()
        .input_extern_file("src/ffi.rs")
        .csharp_class_name("NativeMethods")
        .csharp_namespace("FluentTime.App.Interop")
        .csharp_dll_name("fluenttime_ffi")
        .generate_csharp_file("../../src/FluentTime.App/Interop/NativeMethods.g.cs")
        .unwrap();
}
